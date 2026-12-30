"""Source inventory and line measurements for a throwaway Git object database."""
import copy

import decision as d
import sensitive
from test_records import RecordFixture


class CoverageTests(RecordFixture):
    path = "src/component.cs"

    def measurement(self):
        return self.reports["coverage"]["modules"]["test"]

    def edit_runs(self, edit):
        summary = self.measurement()
        row = self.read(summary["report"])
        edit(row["runs"])
        self.replace(summary, "report", row)
        self.replace_report("coverage")

    def edit_hits(self, edit):
        self.edit_runs(lambda runs: edit(runs[0]["files"][self.path]["hits"]))

    def test_commit_source_calls_in_ordinary_locations_are_mandatory(self):
        for marker in ("RequirePermission", "RequireAuthorization"):
            for call in ("route." + marker, "route. /* policy */\n@" + marker, marker):
                with self.subTest(call=call):
                    source = ("// route.RequirePermission();\n" + call + "\n (policy);").encode("utf-16")
                    _, risk, required, _ = sensitive.inspect_source("src/Business/Actions.cs", source)
                    self.assertTrue(risk)
                    self.assertEqual({2 + call.count("\n")}, required)
        source = (b'var message = ".RequirePermission()";\n/* .RequireAuthorization() */\n'
                  b'endpoint.RequirePermission<Route>(rule).RequireAuthorization();\n'
                  b'route.\\u0052equireAuthorization();')
        self.assertEqual({3, 4}, sensitive.inspect_source(self.path, source)[2])

    def test_other_sensitive_sources_outside_path_screen(self):
        for path, source in (("clients/console/submit.ts", b"return current.tenantId === order.tenantId"),
                             ("src/Host/Worker.cs", b"worker.IgnoreQueryFilters();"),
                             ("src/Tools/Task.cs", b"return provider.Unprotect(data);"),
                             ("tools/persist.py", b"write(invoice.balance)"),
                             ("src/Business/Job.cs", b"service.CreatePreSignedUrl();")):
            with self.subTest(path=path):
                self.assertTrue(sensitive.inspect_source(path, source)[1])

    def test_approved_plan_cannot_omit_a_mandatory_call(self):
        inventory = self.reports["coverage"]["inventory"]
        inventory[self.path]["required"] = [1]
        self.replace_report("coverage")
        with self.assertRaisesRegex(d.Incomplete, "approved release plan"):
            self.review()
        with self.policy(), self.assertRaisesRegex(d.Incomplete, "mandatory source line"):
            self.review()
        inventory.clear()
        self.replace_report("coverage")
        with self.policy(), self.assertRaisesRegex(d.Incomplete, "source inventory"):
            self.review()

    def test_coverage_plan_is_bounded_by_the_git_blob(self):
        for invalid in ([1, 2, 11], [1, 1], [0, 1, 2], [1, 2, True], [2, 1], [1, 2, 99]):
            with self.isolated(lines=invalid):
                self.reports["coverage"]["inventory"][self.path]["lines"] = invalid
                self.replace_report("coverage")
                with self.policy(), self.assertRaisesRegex(d.Incomplete, "executable source lines"):
                    self.review()
        self.reports["coverage"]["inventory"][self.path]["sha256"] = "a"*64
        self.replace_report("coverage")
        with self.policy(), self.assertRaisesRegex(d.Incomplete, "Git bytes"):
            self.review()

    def test_equal_aggregate_cannot_hide_missed_calls(self):
        for index in (0, 1):
            with self.isolated(index=index):
                def move_hit(hits):
                    hits[index][1], hits[-1][1] = 0, 1
                self.edit_hits(move_hit)
                with self.assertRaisesRegex(d.Failed, "required sensitive line"):
                    self.review()
                self.assertEqual(self.check(self.envelope(), self.release), d.REJECTED)

    def test_missing_raw_coverage_or_tampering_is_incomplete(self):
        digest = self.measurement()["report"]
        self.doc["attachments"].pop(digest)
        self.assertEqual(self.check(self.envelope()), d.UNKNOWN)
        self.doc["attachments"][digest] = self.doc["attachments"][self.doc["reports"]["coverage"]]
        self.assertEqual(self.check(self.envelope(), self.release), d.UNKNOWN)

    def test_coverage_replay_requires_known_run_and_source(self):
        for field, value in (("run", "f"*64), ("suite", "other"), ("check", "other"), ("files", {}),
                             ("files", {"src/missing.cs": {}})):
            with self.isolated(field=field):
                self.edit_runs(lambda runs: runs[0].update({field: value}))
                with self.assertRaises(d.Incomplete):
                    self.review()
        self.edit_runs(lambda runs: runs[0]["files"][self.path].update(oid="a"*40))
        with self.assertRaisesRegex(d.Incomplete, "wrong coverage source"):
            self.review()

    def test_invalid_incomplete_duplicate_and_contradictory_raw_hits(self):
        for action in (lambda hits: hits.clear(), lambda hits: hits.pop(),
                       lambda hits: hits.append([10, 3]), lambda hits: hits.append([11, 2]),
                       lambda hits: hits[4].__setitem__(1, -1), lambda hits: hits[4].__setitem__(1, True),
                       lambda hits: hits[4].__setitem__(1, 0), lambda hits: hits[-1].__setitem__(1, 5)):
            with self.isolated(action=action):
                self.edit_hits(action)
                with self.assertRaises(d.Incomplete):
                    self.review()

    def test_union_counts_each_line_once_across_approved_suites(self):
        summary = self.measurement()
        summary["suites"]["storage"] = ["unit"]
        def add_suite(runs):
            storage = copy.deepcopy(runs[0])
            check = self.read(self.doc["checks"]["storage"]["evidence"])
            storage.update(check="storage", run=check["run"])
            runs[0]["files"][self.path]["hits"][0][1] = 0
            runs.append(storage)
        self.edit_runs(add_suite)
        with self.assertRaisesRegex(d.Incomplete, "approved release plan"):
            self.review()
        with self.policy():
            self.assertEqual(self.review(), d.VERIFIED)
            self.edit_runs(lambda runs: runs.append(runs[0]))
            with self.assertRaisesRegex(d.Incomplete, "wrong coverage run"):
                self.review()

    def test_only_passing_suites_on_the_planned_platform_can_contribute(self):
        self.measurement()["platform"] = "other"
        self.replace_report("coverage")
        with self.policy(), self.assertRaisesRegex(d.Incomplete, "suite or platform"):
            self.review()
