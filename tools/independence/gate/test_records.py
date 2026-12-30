"""Adversarial reconciliation tests over the isolated gate fixture only."""
import base64
from contextlib import contextmanager
import copy
import hashlib
from unittest.mock import patch

import decision as d
import evidence
from test_gate import PilotFixture, encode, fixture_environment


class RecordFixture(PilotFixture):
    def read(self, digest):
        return evidence.strict_json(base64.b64decode(self.doc["attachments"][digest]))

    def replace(self, owner, field, record):
        self.doc["attachments"].pop(owner[field])
        owner[field] = self.attach(record)

    def save_check(self, check):
        name = check["name"]
        summary = self.doc["checks"][name]
        self.replace(summary, "evidence", check)
        self.reports["acceptance"]["outcomes"][name]["receipt"] = summary["evidence"]
        self.replace_report("acceptance")

    def policy(self):
        cases = {name: evidence.case_plan(self.read(check["evidence"]))
                 for name, check in self.doc["checks"].items()}
        plan = evidence.signed_plan(self.doc, cases, *(self.reports[k] for k in (
            "provenance", "coverage", "performance", "artifacts", "sbom", "repositories")))
        return fixture_environment(GHAYL_REVIEW_POLICY_SHA256=evidence.checksum(plan))

    def review(self):
        return d.review(self.doc, self.local, self.files)

    @contextmanager
    def isolated(self, **fields):
        with self.subTest(**fields), patch.object(self, "doc", copy.deepcopy(self.doc)), \
                patch.object(self, "reports", copy.deepcopy(self.reports)):
            yield


class ObservationTests(RecordFixture):
    def setUp(self):
        super().setUp()
        self.identity = self.read(self.doc["checks"]["identity"]["evidence"])

    def change_run(self, change):
        check = copy.deepcopy(self.identity)
        run = self.read(check["run"])
        change(run["suites"]["unit"])
        self.replace(check, "run", run)
        case = check["cases"]["case"]
        observation = self.read(case["observation"])
        observation["run"] = check["run"]
        self.replace(case, "observation", observation)
        self.save_check(check)

    def test_missing_records_or_wrong_bytes_fail_even_with_valid_signatures(self):
        for digest in (self.identity["run"], self.identity["cases"]["case"]["observation"],
                       self.reports["performance"]["measurements"]["memory"]["record"]):
            with self.subTest(digest=digest), patch.dict(self.doc["attachments"]):
                self.doc["attachments"].pop(digest)
                self.assertEqual(self.check(self.envelope()), d.UNKNOWN)
                self.doc["attachments"][digest] = encode(b"tampered")
                self.assertEqual(self.check(self.envelope(), self.release), d.UNKNOWN)

    def test_observation_must_be_retrieved_and_cannot_contradict_pass(self):
        for field, value in (("result", "skip"), ("result", "NotExecuted"), ("result", "fail"),
                             ("case", "renamed"), ("suite", "other"), ("platform", "other"),
                             ("tree", "d"*40), ("name", "storage"), ("run", "1"*64), ("execution", " "),
                             ("detail", ""), ("skipped", 1)):
            with self.isolated(field=field, value=value):
                check = copy.deepcopy(self.identity)
                case = check["cases"]["case"]
                observation = self.read(case["observation"])
                observation[field] = value
                self.replace(case, "observation", observation)
                self.save_check(check)
                with self.assertRaises(d.Failed if field == "result" else d.Incomplete):
                    self.review()

    def test_blank_correctly_hashed_bytes_and_orphans_are_rejected(self):
        raw = b" \r\n"
        digest = hashlib.sha256(raw).hexdigest()
        self.doc["attachments"][digest] = encode(raw)
        with self.assertRaisesRegex(d.Incomplete, "unreferenced"):
            self.review()
        case = self.identity["cases"]["case"]
        self.doc["attachments"].pop(case["observation"])
        case["observation"] = digest
        self.save_check(self.identity)
        with self.assertRaisesRegex(d.Incomplete, "blank observation"):
            self.review()

    def test_suite_requires_matching_counts_and_every_discovered_id(self):
        for field, value in (("executed", 0), ("passed", True), ("total", 2), ("failed", 1),
                             ("skipped", 1), ("filtered", 1), ("discovered", ["case", "case"]),
                             ("discovered", ["other"]), ("discovered", []), ("platform", "other")):
            with self.isolated(field=field, value=value):
                self.change_run(lambda suite: suite.update({field: value}))
                with self.assertRaises((d.Incomplete, d.Failed)):
                    self.review()

    def test_platform_or_tool_change_requires_a_new_plan(self):
        for field in ("tool", "platform"):
            with self.isolated(field=field):
                check = copy.deepcopy(self.identity)
                target = check if field == "tool" else check["cases"]["case"]
                target[field] = "different"
                self.save_check(check)
                with self.assertRaisesRegex(d.Incomplete, "approved release plan"):
                    self.review()

    def test_two_cases_require_distinct_executions(self):
        self.change_run(lambda suite: suite.update(discovered=["case", "second"], total=2, executed=2, passed=2))
        summary = self.doc["checks"]["identity"]
        check = self.read(summary["evidence"])
        case = check["cases"]["case"]
        observation = self.read(case["observation"])
        observation["case"] = "second"
        check["cases"]["second"] = dict(case, observation=self.attach(observation))
        summary["executed"] = 2
        self.reports["acceptance"]["outcomes"]["identity"].update(required=2, passed=2)
        self.save_check(check)
        with self.policy():
            with self.assertRaisesRegex(d.Incomplete, "reused test execution"):
                self.review()
            observation["execution"] = "two"
            self.replace(check["cases"]["second"], "observation", observation)
            self.save_check(check)
            self.assertEqual(self.review(), d.VERIFIED)


class PairedMeasurementTests(RecordFixture):
    def change_samples(self, name, edit):
        metric = self.reports["performance"]["measurements"][name]
        samples = self.read(metric["record"])
        edit(samples)
        self.replace(metric, "record", samples)
        self.replace_report("performance")

    def test_adverse_raw_medians_override_favorable_summaries(self):
        for metric, value in (("latency", 9), ("memory", 9), ("throughput", 1)):
            with self.isolated(metric=metric):
                self.change_samples(metric, lambda row: row["pairs"][0].update(observed=value))
                with self.assertRaisesRegex(d.Failed, "measured performance budget"):
                    self.review()

    def test_all_trial_pairs_must_match_the_measurement(self):
        for field, value in (("unit", "other"), ("metric", "latency"), ("commit", "e"*40),
                             ("pairs", []), ("observed", 4)):
            with self.isolated(field=field):
                self.change_samples("memory", lambda row: row.update({field: value}))
                with self.assertRaises(d.Incomplete):
                    self.review()
        for field, value in (("index", 2), ("index", True), ("baseline", -1),
                             ("baseline", 4), ("observed", False), ("observed", 3)):
            with self.isolated(field=field, value=value):
                self.change_samples("memory", lambda row: row["pairs"][0].update({field: value}))
                with self.assertRaises(d.Incomplete):
                    self.review()

    def test_sample_count_is_precommitted(self):
        self.reports["performance"]["measurements"]["latency"]["pairs"] = 3
        self.change_samples("latency", lambda row: row["pairs"].append(dict(index=3, baseline=4, observed=4)))
        with self.assertRaisesRegex(d.Incomplete, "approved release plan"):
            self.review()
        with self.policy():
            self.assertEqual(self.review(), d.VERIFIED)
