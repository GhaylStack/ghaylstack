"""Synthetic fixtures only. No product, Git, credentials, or network required."""
import json
import unittest
from unittest.mock import Mock, patch

import hosted
import records
import review

SHA = "a" * 40
NAME = "Chat.Tests"
LOG = b"Passed! - Failed: 0, Passed: 1, Skipped: 0, Total: 1, Duration: 1s - Chat.Tests.dll"
CMD = ["dotnet", "test", "src/Tests/" + NAME, "-c", "Release", "--no-build", "--logger",
       "trx;LogFileName=" + NAME + ".trx"]


def encode(data):
    return json.dumps(data).encode()


def totals():
    values = dict.fromkeys(records.COUNTERS, "0")
    values.update(total="1", executed="1", passed="1")
    return values


def fixture(log=LOG, trx=None, **changes):
    data = {"commit": SHA, "name": NAME, "command": CMD, "cwd": ".", "timed_out": False, "exit": 0,
            "logSHA256": records.digest(LOG), "counters": {"total": 1, "executed": 1, "passed": 1}}
    data.update(changes)
    attrs = " ".join(f'{k}="{v}"' for k, v in totals().items())
    if trx is None:
        trx = (f'<TestRun><Results><UnitTestResult testName="A.B.C" executionId="42" outcome="Passed"/>'
               f'</Results><ResultSummary outcome="Completed"><Counters {attrs}/></ResultSummary></TestRun>').encode()
    return Folder({NAME + ".json": encode(data), NAME + ".log": log, NAME + ".trx": trx})


class Folder(dict):
    def __truediv__(self, name):
        if name not in self:
            raise FileNotFoundError
        return Mock(read_bytes=Mock(return_value=self[name]))


def report():
    return {"version": 1, "parameters": "--vulnerable --include-transitive",
            "sources": ["https://api.nuget.org/v3/index.json"], "projects": [{"path": "src/A.csproj"}]}


def npm():
    return {"auditReportVersion": 2, "vulnerabilities": {"pkg": {"severity": "high"}},
            "metadata": {"dependencies": {"total": 6}, "vulnerabilities": {
                "critical": 0, "high": 1, "low": 0, "moderate": 0, "info": 0, "total": 1}}}


def run_data():
    steps = [["Check out the independently pinned test subject", "success"],
             ["Run against disposable test containers", "success"],
             ["Record counters and check that nothing was silently skipped", "success"]]
    return {"subject": SHA, "scope": "containers", "driver": "b" * 40, "run": 5,
            "url": "https://github.com/GhaylStack/ghaylstack/actions/runs/5",
            "jobs": [{"id": idx, "name": name, "conclusion": "success", "steps": steps, "checks": [
                LOG.decode().replace(NAME, name.split(" / ")[1]), "Acceptance counters " + json.dumps(totals())]}
                     for idx, name in enumerate(sorted(hosted.JOBS), 1)]}


class EvidenceTests(unittest.TestCase):
    def test_strict_json(self):
        for data in (b'{"high":4,"high":0}', b'{"x":{"y":true,"y":false}}', b'[NaN]', b'Infinity'):
            with self.assertRaises(ValueError):
                records.decode(data)

    def test_subject_and_integrity(self):
        for case in (fixture(log=b"edited"), fixture(timed_out=True), fixture(commit="f" * 40), fixture(exit=False)):
            with self.assertRaises(ValueError):
                records.record(case, NAME, SHA)

    def test_no_fabricated_success_for_missing_records(self):
        with self.assertRaises(FileNotFoundError):
            records.record(Folder(), NAME, SHA)

    def test_result_rows_counts_and_log_agree(self):
        self.assertTrue(records.test_run(fixture(), SHA, NAME)["complete"])
        self.assertFalse(records.test_run(fixture(exit=1), SHA, NAME)["complete"])
        with self.assertRaises(ValueError):
            records.test_run(fixture(counters={"total": 2, "executed": 1, "passed": 1}), SHA, NAME)

    def test_reject_missing_or_external_xml_rows(self):
        for body in (b"<TestRun/>", b'<!DOCTYPE TestRun><TestRun/>'):
            with self.assertRaises(ValueError):
                records.test_run(fixture(trx=body), SHA, NAME)

    def test_coverage_merges_repeated_line_numbers(self):
        document = b"""<coverage><packages><package><classes>
        <class filename="X.cs"><lines><line number="1" hits="1"/></lines></class>
        <class filename="X.cs"><lines><line number="1" hits="0"/><line number="2" hits="0"/></lines></class>
        </classes></package></packages></coverage>"""
        self.assertEqual(records.line_hits(document, {"X.cs"}), {"X.cs": {1: True, 2: False}})

    def test_nuget_project_set(self):
        self.assertEqual(records.nuget(report(), {"src/A.csproj"})["high"], 0)
        with self.assertRaises(ValueError):
            records.nuget(report(), {"src/A.csproj", "src/B.csproj"})

    def test_vulnerable_direct_and_transitive_entries(self):
        data = report()
        def packages(severity):
            return [{"id": "X", "resolvedVersion": "1", "vulnerabilities": [
                {"severity": severity, "advisoryurl": "https://example.invalid/1"}]}]
        data["projects"][0]["frameworks"] = [{"framework": "net11.0", "topLevelPackages": packages("Critical"),
                                               "transitivePackages": packages("High")}]
        counts = records.nuget(data)
        self.assertEqual((counts["high"], counts["critical"]), (1, 1))

    def test_incomplete_nuget_data(self):
        for key, val in (("parameters", "--vulnerable"), ("projects", []), ("sources", []), ("problems", ["error"])):
            with self.assertRaises(ValueError):
                records.nuget({**report(), key: val})

    def test_npm_reconciles_metadata(self):
        self.assertEqual(records.npm(npm())["high"], 1)
        for n in (True, 0, -1, 2):
            data = npm()
            data["metadata"]["vulnerabilities"]["high"] = n
            with self.assertRaises(ValueError):
                records.npm(data)

    def test_npm_report_errors_and_unknown_severity(self):
        data = npm()
        data["vulnerabilities"]["pkg"]["severity"] = "unrated"
        for doc in (data, {**npm(), "error": {"code": 1}}):
            with self.assertRaises(ValueError):
                records.npm(doc)

    def test_middleware_and_api_are_independent(self):
        data = run_data()
        self.assertTrue(hosted.workflow(encode(data), SHA, 5, "containers")["complete"])
        data["jobs"][0]["conclusion"] = "failure"
        self.assertFalse(hosted.workflow(encode(data), SHA, 5, "containers")["complete"])
        data["jobs"].pop()
        with self.assertRaises(ValueError):
            hosted.workflow(encode(data), SHA, 5, "containers")

    def test_wrong_workflow_or_subject(self):
        for label, val in (("subject", "b" * 40), ("run", 6), ("url", "https://example.invalid/5")):
            with self.assertRaises(ValueError):
                hosted.workflow(encode({**run_data(), label: val}), SHA, 5, "containers")

    def test_omitted_skipped_or_nonmatching_counters(self):
        for action in ("omit", "skip", "disagree"):
            data = run_data()
            job = data["jobs"][0]
            if action == "omit":
                job["checks"].pop()
            elif action == "skip":
                job["steps"][1][1] = "skipped"
                self.assertFalse(hosted.workflow(encode(data), SHA, 5, "containers")["complete"])
                continue
            else:
                job["checks"][0] = job["checks"][0].replace("Passed: 1", "Passed: 0")
            with self.assertRaises(ValueError):
                hosted.workflow(encode(data), SHA, 5, "containers")

    def test_restore_requires_every_stage_and_matching_data(self):
        original = {**dict.fromkeys(hosted.CHECKSUMS, "d" * 64), **dict.fromkeys(hosted.METRICS, 2)}
        comparison = {k: original.copy() for k in hosted.STAGES}
        self.assertTrue(hosted.rehearsal({"comparison": comparison})["complete"])
        comparison["upgraded"]["keys"] = 1
        self.assertFalse(hosted.rehearsal({"comparison": comparison})["complete"])
        del comparison["upgraded"]
        with self.assertRaises(ValueError):
            hosted.rehearsal({"comparison": comparison})

    def test_trx_skips_cannot_disappear_behind_an_exit_zero(self):
        content = fixture()[NAME + ".trx"]
        skipped = content.replace(b'outcome="Passed"', b'outcome="NotExecuted"')
        skipped = skipped.replace(b'passed="1"', b'passed="0"').replace(b'executed="1"', b'executed="0"')
        log = LOG.replace(b"Skipped: 0", b"Skipped: 1").replace(b"Passed: 1", b"Passed: 0")
        data = fixture(log=log, trx=skipped, logSHA256=records.digest(log),
                       counters={"total": 1, "passed": 0, "executed": 0})
        result = records.test_run(data, SHA, NAME)
        self.assertEqual(result["skipped"], 1)
        self.assertFalse(result["complete"])

    def test_filtered_test_records_do_not_cover_a_suite(self):
        with self.assertRaises(ValueError):
            records.test_run(fixture(command=[*CMD, "--filter", "A.B.C"]), SHA, NAME)

    def test_reject_different_npm_client(self):
        log = encode(npm())
        meta = {"name": "admin-audit", "commit": SHA, "logSHA256": records.digest(log),
                "command": ["npm", "audit", "--json"], "cwd": "clients/mobile", "exit": 0, "timed_out": False}
        with self.assertRaises(ValueError):
            records.audit(Folder({"admin-audit.json": encode(meta), "admin-audit.log": log}), SHA, "admin")

    def test_hash_must_be_full_and_directory_is_local(self):
        self.assertFalse(records.full_sha("abc"))
        self.assertFalse(records.full_sha("0" * 40))
        with self.assertRaises(ValueError):
            review.inspect(None, None, SHA, "../parent")

    @patch("review.source", return_value=("b" * 40, {"src/A.csproj"}, []))
    def test_empty_review_has_specific_blockers(self, _source):
        folder = Mock()
        folder.__truediv__ = Mock(return_value=folder)
        folder.glob.return_value = []
        folder.read_bytes.side_effect = FileNotFoundError
        issues = review.inspect(folder, None, SHA, "empty")["issues"]
        for issue in ("nuget-audit missing", "Multitenancy.Tests missing", "containers missing", "rehearsal missing"):
            self.assertIn(issue, issues)


if __name__ == "__main__":
    unittest.main()
