"""Exercise the sanitized review contract without creating any product evidence."""
import hashlib
from unittest.mock import patch

import decision as d
import evidence
from reviews import validate_manifest
from test_gate import encode, fixture_environment
from test_records import RecordFixture


class ReviewTests(RecordFixture):
    path = "src/component.cs"
    package = "GhaylStack.CLI.2.0.0.nupkg"

    def test_package_checksums_must_be_retrieved_and_match_each_asset(self):
        manifest = self.reports["artifacts"]["checksums"]
        first, second = manifest.splitlines()
        other_hash = second[:64] + first[64:]
        for text in ("", " ", first, first + "\n" + first, other_hash + "\n" + second,
                     first + "\n" + second.replace(".nupkg", ".zip")):
            with self.isolated(text=text):
                self.reports["artifacts"].update(checksums=text,
                                                 manifest=hashlib.sha256(text.encode("ascii")).hexdigest())
                self.replace_report("artifacts")
                with self.policy(), self.assertRaises(d.Incomplete):
                    self.review()
        self.reports["artifacts"]["checksums"] = manifest.replace("\n", "\r\n")
        self.replace_report("artifacts")
        with self.assertRaisesRegex(d.Incomplete, "altered checksum manifest"):
            self.review()

    def test_development_image_manifest_has_exact_names_order_and_line_endings(self):
        commit = self.doc["commit"]
        report = dict(version="dev-" + commit, items={"api":{"sha256":"a"*64}, "migrator":{"sha256":"b"*64}})
        text = "a"*64 + "  ghaylstack-api\n" + "b"*64 + "  ghaylstack-db-migrator\n"
        for value in (text, text.strip(), text.replace("\n","\r\n"), text.replace("  ", " *"),
                      "".join(reversed(text.splitlines(keepends=True)))):
            report.update(checksums=value, manifest=hashlib.sha256(value.encode("ascii")).hexdigest())
            if value == text:
                validate_manifest(report, commit)
            else:
                with self.assertRaisesRegex(d.Incomplete, "development image checksums"):
                    validate_manifest(report, commit)

    def test_standalone_replay_also_verifies_exact_raw_bytes(self):
        blobs = {key:d.b64(value) for key, value in self.doc["attachments"].items()}
        key = self.reports["licenses"]["components"]["root"]["record"]
        blobs[key] += b" "
        with self.assertRaisesRegex(d.Incomplete, "invalid rights attachment digest"):
            evidence.validate(self.doc, blobs, None)

    def change(self, name, route, edit):
        """Replace an attachment and all enclosing report references, preserving valid hashes."""
        owner = self.reports[name]
        for key in route[:-1]:
            owner = owner[key]
        row = self.read(owner[route[-1]])
        edit(row)
        self.replace(owner, route[-1], row)
        self.replace_report(name)
        if name == "provenance":
            self.doc["files"][self.path]["evidence"] = self.doc["reports"][name]
            inventory = self.reports["repositories"]["inventory"]
            inventory[d.REPO]["ledger"] = evidence.checksum(self.reports[name]["entries"])
            self.replace_report("repositories")

    def test_underlying_review_bytes_are_mandatory_and_hashed(self):
        kinds = {"origin", "validation", "rights", "scan", "rubric", "build", "composition",
                 "recovery", "comparison"}
        for digest in list(self.doc["attachments"]):
            kind = self.read(digest)["schema"].split(".")[1]
            if kind not in kinds:
                continue
            kinds.remove(kind)
            with self.subTest(kind=kind), patch.dict(self.doc["attachments"]):
                self.doc["attachments"].pop(digest)
                with self.assertRaisesRegex(d.Incomplete, "missing or blank " + kind):
                    self.review()
                self.doc["attachments"][digest] = encode(b"altered")
                with self.assertRaisesRegex(d.Incomplete, "invalid evidence digest"):
                    self.review()
        self.assertFalse(kinds)

    def test_review_cannot_be_replayed_for_a_different_subject_or_item(self):
        for name, route, field, value in (
            ("provenance", ("entries",self.path,"record"), "oid", "5"*40),
            ("provenance", ("entries",self.path,"record"), "comparisons", {}),
            ("provenance", ("entries",self.path,"record"), "reviewer", "test-author"),
            ("quality", ("modules","test","rubric"), "reviewer", "other"),
            ("quality", ("modules","test","rubric"), "scoreTenths", 96),
            ("quality", ("modules","test","rubric"), "findings", {"security": " "}),
            ("sbom", ("validation",), "sbom", "e"*64),
            ("sbom", ("validation",), "specVersion", "different"),
            ("licenses", ("components","leaf","record"), "name", "library"),
            ("licenses", ("components","leaf","record"), "basis", " "),
            ("licenses", ("components","leaf","record"), "license", "different"),
            ("artifacts", ("items", self.package, "origin"), "builder", ""),
            ("artifacts", ("items", self.package, "origin"), "inputs", ["unknown"]),
            ("artifacts", ("items", self.package, "origin"), "size", True),
            ("artifacts", ("items", self.package, "origin"), "version", "another"),
            ("artifacts", ("items", self.package, "composition"), "components", ["unknown"]),
            ("artifacts", ("items", self.package, "composition"), "sha256", "a"*64),
            ("security", ("scans","direct","record"), "targets", {}),
            ("security", ("scans","source","record"), "tree", "9"*40),
            ("migration", ("checkpoints","rollback","record"), "isolated", False),
            ("compatibility", ("contracts","api","comparison"), "cases", {}),
        ):
            with self.isolated(report=name, field=field):
                self.change(name, route, lambda row: row.update({field: value}))
                with self.policy(), self.assertRaises(d.Incomplete):
                    self.review()

    def test_adverse_review_details_override_a_positive_summary(self):
        for name, route, edit in (
            ("sbom", ("validation",), lambda row: row.update(errors=["fixture error"])),
            ("licenses", ("components","root","record"), lambda row: row.update(noticesPreserved=False)),
            ("security", ("scans","transitive","record"),
             lambda row: row["targets"]["leaf"].update(findings={"fixture":"high"})),
            ("security", ("scans","source","record"),
             lambda row: row["targets"][self.path].update(findings={"fixture":"critical"})),
            ("compatibility", ("contracts","api","comparison"),
             lambda row: row["cases"]["fixture"].update(result="regressed")),
        ):
            with self.isolated(report=name, route=route):
                self.change(name, route, edit)
                with self.assertRaises(d.Failed):
                    self.review()

    def test_unknown_or_incomplete_security_observations_do_not_count_as_clean(self):
        for target in (dict(complete=False, findings={}), dict(complete=True, findings={"issue":"unknown"})):
            with self.isolated(result=target):
                self.change("security", ("scans","direct","record"),
                            lambda row: row.update(targets={"library": target}))
                with self.assertRaises(d.Incomplete):
                    self.review()

    def test_equal_totals_cannot_mask_recovery_or_comparison_changes(self):
        for domain, route, edit in (
            ("migration", ("checkpoints","restore","record"),
             lambda row: row["snapshots"]["files"].update(after=["files-1","another"])),
            ("migration", ("checkpoints","upgrade","record"),
             lambda row: row["snapshots"]["permissions"].update(before=["repeat","repeat"])),
            ("compatibility", ("contracts","cli","comparison"),
             lambda row: row["cases"]["fixture"].update(before="different")),
        ):
            with self.isolated(domain=domain, route=route):
                self.change(domain, route, edit)
                with self.assertRaises(d.Incomplete):
                    self.review()

    def test_approved_scope_binds_targets_contract_cases_and_recovery_sizes(self):
        for domain, route, value in (
            ("security", ("scans","direct","targets"), ["leaf"]),
            ("compatibility", ("contracts","api","required"), ["renamed"]),
            ("migration", ("checkpoints","backup","users","items"), 7),
        ):
            with self.isolated(domain=domain):
                owner = self.reports[domain]
                for key in route[:-1]:
                    owner = owner[key]
                owner[route[-1]] = value
                self.replace_report(domain)
                with self.assertRaisesRegex(d.Incomplete, "approved release plan"):
                    self.review()

    def test_peer_review_matches_the_separate_revision_and_all_dispositions(self):
        peer, revision = "fixture-repository", "e"*40
        self.doc["repositories"][peer] = revision
        self.doc["organizationCount"] = 2
        scope = hashlib.sha256(("\n".join(sorted(self.doc["repositories"]))+"\n").encode()).hexdigest()
        peer_ledger = self.receipt("ledger", peer, reviewer=self.doc["reviewers"]["04"], revision=revision,
                                   entries={"opaque-id":dict(decision="original", rationale="Fixture comparison")})
        self.reports["repositories"]["inventory"][peer] = dict(commit=revision, files=1,
                                                                ledger=peer_ledger, unverified=0, inherited=0)
        self.replace_report("repositories")
        with fixture_environment(GHAYL_REPOSITORY_SET_SHA256=scope):
            with self.policy():
                self.assertEqual(self.review(), d.VERIFIED)
                with patch.dict(self.doc["attachments"]):
                    self.doc["attachments"].pop(peer_ledger)
                    with self.assertRaisesRegex(d.Incomplete, "missing or blank ledger"):
                        self.review()
            for field, value in (("revision", "b"*40), ("entries", {})):
                with self.isolated(field=field):
                    self.change("repositories", ("inventory",peer,"ledger"), lambda row: row.update({field:value}))
                    with self.policy(), self.assertRaisesRegex(d.Incomplete, "peer ledger"):
                        self.review()
            self.change("repositories", ("inventory",peer,"ledger"),
                        lambda row: row["entries"]["opaque-id"].update(decision="inherited"))
            with self.policy(), self.assertRaisesRegex(d.Failed, "unresolved peer source"):
                self.review()
