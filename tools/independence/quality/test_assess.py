"""Offline regression tests. All examples use synthetic, non-authorizing data."""
from copy import deepcopy
from io import BytesIO
import unittest
from zipfile import ZipFile

from assess import INCOMPLETE, REJECTED, matrix
from distribution import inspect_template
from evidence import BASE, coverage, coverage_rows, docker, git_id, identifier, number, parse, rehearsal, relative, root_oid
from performance import METRICS, recompute
from review import compare, differences

SUBJECT = "1" * 40
DRIVER = "2" * 40
PATH = "src/Modules/One/Service.cs"


def demo():
    row = {"name": "One.Tests", "passed": 2, "executed": 2, "total": 2, "notExecuted": 0,
           "code": 0, "failed": 0, "trx": "a" * 64}
    return {"subject": SUBJECT, "conclusion": "success", "evidence": {
        "subject": [{"sha": SUBJECT, "base": BASE, "suites": 1, "changedProducts": 1, "settingsSha256": "f" * 64}],
        "execution": [{**row, "observed": 2}],
        "suite": [{**row, "copies": 2, "mapped": 10, "coverage": "b" * 64}],
        "file": [{"path": PATH, "lines": 11, "hit": 8, "missed": "1,3-4"}],
        "scope": [{"group": "src/Modules/One", "lines": 11, "hit": 8, "unmeasured": 0}],
        "complete": [{"suites": 1, "productFiles": 1, "failed": []}]}}


def benchmark():
    head = {"kind": "inputs", "candidate": SUBJECT, "baseline": BASE, "pairs": 2,
            "probe_commit": DRIVER, "probe_sha256": "c" * 64}
    end = {"kind": "complete", "workloads": 1, "metrics": len(METRICS), "pairs": 2}
    rows = [head, {"kind": "fixture", "samples": 1, "frequency": 1}, end]
    for pair in (1, 2):
        for position, label in ((pair, "baseline"), (3 - pair, "candidate")):
            rows.append({"kind": "trial", "pair": pair, "position": position, "subject": label,
                         "name": "probe", "batch": 1, "operations": 1, "elapsed_ticks": 1,
                         "allocated_bytes": 1, **dict.fromkeys(METRICS, 1)})
    for key in METRICS:
        rows.append({"kind": "comparison", "name": "probe", "metric": key,
                     "baseline": 1, "candidate": 1, "baseline_mad": 0, "candidate_mad": 0,
                     "median_pct": 0, "paired_mad_pct": 0, "paired_delta": 0, "paired_pct": [0, 0],
                     "signal": "within_band"})
    return rows, [head, end]


class EvidenceTests(unittest.TestCase):
    def test_json_and_integer_integrity(self):
        for bad in ('{"x":1,"x":2}', '{"x":NaN}', '{"x":Infinity}'):
            with self.assertRaises(ValueError):
                parse(bad)
        for n in (-1, 1.0, True, None):
            with self.assertRaises(ValueError):
                number(n)

    def test_paths_and_pins(self):
        for p in ("../a", "a/..", "C:\\temp", "a//b", "x:y", "/absolute", "a\0b"):
            with self.assertRaises(ValueError):
                relative(p)
        for sha in ("main", "0" * 40, "1" * 39, "a" * 41, "G" * 40):
            with self.assertRaises(ValueError):
                identifier(sha)

    def test_tree_detects_mode_and_path_changes(self):
        entry = {"oid": git_id(b"blob", b"example"), "mode": "100644"}
        oid = root_oid({"x/a": entry})
        self.assertNotEqual(oid, root_oid({"x/b": entry}))
        self.assertNotEqual(oid, root_oid({"x/a": {**entry, "mode": "100755"}}))
        with self.assertRaises(ValueError):
            root_oid({"x": entry, "x/a": entry})

    def test_complete_measurement_still_withholds_sensitive_claim(self):
        scope = coverage(demo(), SUBJECT, {PATH}, ["One.Tests"])
        self.assertIsNone(scope["sensitiveCoverage"])
        self.assertEqual(scope["total"], 2)
        self.assertEqual(len(scope["below90"]), 1)

    def test_wrong_revision_path_suite_or_baseline_rejected(self):
        for sha, files, projects in [(DRIVER, {PATH}, ["One.Tests"]), (SUBJECT, set(), ["One.Tests"]),
                                     (SUBJECT, {PATH}, ["Other.Tests"])]:
            with self.assertRaises(ValueError):
                coverage(demo(), sha, files, projects)
        bad = demo()
        bad["evidence"]["subject"][0]["base"] = DRIVER
        with self.assertRaises(ValueError):
            coverage(bad, SUBJECT, {PATH}, ["One.Tests"])

    def test_unverified_or_repeated_execution_cannot_pass(self):
        for key, value in (("trx", "d" * 64), ("failed", False), ("total", 1), ("observed", 0), ("code", 1)):
            bad = demo()
            bad["evidence"]["execution"][0][key] = value
            with self.assertRaises(ValueError):
                coverage(bad, SUBJECT, {PATH}, ["One.Tests"])
        bad = demo()
        bad["evidence"]["execution"] *= 2
        with self.assertRaises(ValueError):
            coverage(bad, SUBJECT, {PATH}, ["One.Tests"])

    def test_missing_and_overlapping_lines(self):
        for value in ("", "1,1,2", "9-7", "5", "0,2,3"):
            bad = demo()["evidence"]
            bad["file"][0]["missed"] = value
            with self.assertRaises(ValueError):
                coverage_rows(bad["file"], bad["scope"])

    def test_exact_boundary_and_zero_lines_are_separate(self):
        rows = [{"path": PATH, "hit": 9, "lines": 10, "missed": "2"},
                {"path": PATH + ".generated.cs", "hit": 0, "lines": 0, "missed": ""}]
        scopes = [{"group": "src/Modules/One", "hit": 9, "lines": 10, "unmeasured": 1}]
        result = coverage_rows(rows, scopes)
        self.assertEqual(result["below90"], [])
        self.assertEqual(len(result["unmeasured"]), 1)
        scopes[0]["hit"] += 1
        with self.assertRaises(ValueError):
            coverage_rows(rows, scopes)

    def test_docker_non_zero_exceptions(self):
        payload = '{"total":"1","passed":"1","executed":"1","notExecuted":"0","failed":"0","error":"1"}'
        with self.assertRaises(ValueError):
            docker({"checks": ["Acceptance counters " + payload, "TRX SHA-256 " + "1" * 64]})

    def test_recovery_checks_all_stages(self):
        baseline = dict.fromkeys(("rows", "tables", "objects", "keys", "identity.Users", "tenant.Tenants",
                                  "audit.AuditRecords", "files.FileAssets", "public.__EFMigrationsHistory"), 1)
        baseline.update(dict.fromkeys(("external_sha256", "metadata_sha256", "rows_sha256"), "f" * 64))
        stages = {k: baseline.copy() for k in ("baseline", "after backup", "restored before upgrade", "upgraded",
                                               "second apply", "candidate recovery", "rollback before old binary",
                                               "rollback after old binary")}
        self.assertFalse(rehearsal(stages)["productionProof"])
        stages["candidate recovery"]["keys"] = 0
        with self.assertRaises(ValueError):
            rehearsal(stages)
        del stages["candidate recovery"]
        with self.assertRaises(ValueError):
            rehearsal(stages)

    def test_duplicate_contract_entries_are_counted(self):
        self.assertEqual(differences([1, 1, 2], [1, 2])["removedOrChanged"], 1)
        before = {"manifest": {"toolSources": {"x": "a"}}, "behavior": [{"id": "x"}]}
        after = deepcopy(before)
        after["manifest"]["toolSources"]["x"] = "b"
        with self.assertRaises(ValueError):
            compare(before, after)

    def test_package_uses_exact_allowlist_and_detects_carried_source(self):
        buf = BytesIO()
        with ZipFile(buf, "w") as archive:
            archive.writestr("content/" + PATH, b"sample\r\n")
        oid = git_id(b"blob", b"sample\n")
        with ZipFile(buf) as archive:
            info = inspect_template(archive, [PATH], {PATH: {"oid": oid}}, [{"oid": oid, "currentPath": PATH}])
            self.assertEqual(info["crlfOnly"], 1)
            self.assertEqual(info["inheritedInTemplate"], [PATH])
            with self.assertRaises(ValueError):
                inspect_template(archive, [], {PATH: {"oid": oid}}, [])

    def test_benchmark_recomputed_and_scope_separated(self):
        rows, pins = benchmark()
        self.assertIsNone(recompute(rows, SUBJECT, DRIVER, pins)["approvedBudget"])
        for args in ((DRIVER, DRIVER, pins), (SUBJECT, SUBJECT, pins), (SUBJECT, DRIVER, [])):
            with self.assertRaises(ValueError):
                recompute(rows, *args)

    def test_benchmark_aggregate_tamper_or_missing_trial(self):
        rows, pins = benchmark()
        rows[-1]["paired_pct"][0] = 0.1
        with self.assertRaises(ValueError):
            recompute(rows, SUBJECT, DRIVER, pins)
        rows, pins = benchmark()
        del rows[3]
        with self.assertRaises(ValueError):
            recompute(rows, SUBJECT, DRIVER, pins)

    def test_module_absence_of_hits_is_incomplete(self):
        for retained, expected in (([], INCOMPLETE), ([{"currentPath": PATH}], REJECTED)):
            rows = matrix([PATH], {"retained": retained}, {"operational": [], "violations": []}, {},
                          {"routeChanges": [], "routeOwners": {}}, {"measurements": {}})
            self.assertEqual(rows["Module / One"]["decision"], expected)
            self.assertIsNone(rows["Module / One"]["scoreOutOf10"])


if __name__ == "__main__":
    unittest.main()
