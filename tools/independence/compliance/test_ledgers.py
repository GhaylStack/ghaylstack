"""Offline license comparisons using synthetic Git trees, locks and package metadata."""
from __future__ import annotations

import base64
import contextlib
import csv
import io
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

from audit import generate, main, validate
from ledgers import CURRENT
from model import BASE, encode, sha, strict, table
from test_compliance import mock_tree


def rows(raw):
    return list(csv.DictReader(io.StringIO(raw.decode())))


def replace(raw, **fields):
    data = rows(raw)
    data[0].update(fields)
    return table(data[0].keys(), [row.values() for row in data])


def fixture(cache):
    digest = base64.b64encode(bytes(64)).decode()
    root = {"name": "client", "dependencies": {"@demo/pkg": "1.0.0"}}
    item = {"version": "1.0.0", "license": "MIT", "integrity": "sha512-" + digest}
    lock = {"lockfileVersion": 3, "packages": {"": root, "node_modules/@demo/pkg": item}}
    files = {
        "clients/demo/package.json": encode(root),
        "clients/demo/package-lock.json": encode(lock),
        "licenses/npm-licenses.csv": "app,package,version,license,lock_path,direct,dev_only\n"
                                     "demo,@demo/pkg,1.0.0,ISC,node_modules/@demo/pkg,1,0\n",
        "licenses/nuget-licenses.csv": "package,version,declaration,license,license_url,source,"
                                       "bundled_evidence,relationship,projects\n"
                                       "Old,2.0.0,expression,MIT,,,,direct,App\n",
    }
    for name in ("A", "B"):
        folder = cache / name.lower() / "1.0.0"
        folder.mkdir(parents=True)
        (folder / ".nupkg.metadata").write_bytes(encode({"contentHash": digest}))
        (folder / (name.lower() + ".nuspec")).write_bytes((
            f"<package><metadata><id>{name}</id><version>1.0.0</version>"
            '<license type="expression">MIT</license></metadata></package>').encode())
        files[f"src/{name}/App.csproj"] = (
            f'<Project><ItemGroup><PackageReference Include="{name}" Version="1.0.0" /></ItemGroup></Project>')
        graph = {name: {"type": "Direct", "requested": "1.0.0", "resolved": "1.0.0", "contentHash": digest}}
        if name == "A":
            graph[name]["dependencies"] = {"B": "1.0.0"}
            graph["B"] = {"type": "Transitive", "resolved": "1.0.0", "contentHash": digest}
        files[f"src/{name}/packages.lock.json"] = encode({"version": 2, "dependencies": {"net11.0": graph}})
    return files


class LedgerTests(unittest.TestCase):
    def setUp(self):
        self.cache = Path(self.enterContext(TemporaryDirectory()))
        self.files = fixture(self.cache)
        self.legacy = self.collect()
        for kind, path in CURRENT.items():
            self.files[path] = self.legacy[kind + "-observed.csv"]

    def collect(self):
        return generate(mock_tree(self.files), None, None, self.cache)

    def test_historical_drift_survives_exact_copies_without_suggesting_clearance(self):
        original = strict(self.legacy["summary.json"])["coverage"]
        self.assertNotIn("historical-ledger-diff.csv", self.legacy)
        self.assertNotIn("currentLedgers", original["checks"])
        self.assertEqual(original["ledgerDiff"], {"npm/license-or-flags-differ": 1,
                         "nuget/absent-from-ledger": 2, "nuget/outside-observed-graph": 1})
        self.files[CURRENT["npm"]] = self.files[CURRENT["npm"]].replace(b"\n", b"\r\n")
        result = self.collect()
        self.assertEqual(result["historical-ledger-diff.csv"], self.legacy["ledger-diff.csv"])
        self.assertEqual(rows(result["ledger-diff.csv"]), [])
        summary = strict(result["summary.json"])
        self.assertEqual(summary["coverage"]["historicalLedgerDiff"], original["ledgerDiff"])
        checks = summary["coverage"]["checks"]
        self.assertEqual(checks["currentLedgers"], {"collectionGaps": 2, "differences": 0})
        self.assertEqual(summary["coverage"]["gapStages"], {
            "throughLedgerComparison": 0, "provenance": 2, "buildInputs": 0,
            "localPackages": 0, "graphFinalization": 0})
        self.assertEqual({row["code"] for row in rows(result["gaps.csv"])},
                         {"no-top-level-license", "upstream-notice-or-grant-risk"})
        self.assertTrue(checks["dependencyGraph"]["complete"])
        self.assertIsNone(summary["licenseViolations"])
        self.assertFalse(summary["signed"])
        self.assertEqual(summary["status"], "VERIFICATION INCOMPLETE")
        self.assertIn("ledgers.py", summary["tool"])
        for kind, path in CURRENT.items():
            self.assertIn(path, checks[kind + "ObservedCopies"])
        package = rows(result["nuget-observed.csv"])[1]
        self.assertEqual(package["relationship"], "direct,transitive")
        self.assertEqual(package["projects"], "src/A/App.csproj,src/B/App.csproj")

    def test_every_column_and_unmatched_identity(self):
        for kind, path in CURRENT.items():
            original = self.files[path]
            for field, value in rows(original)[0].items():
                with self.subTest(kind=kind, field=field):
                    self.files[path] = replace(original, **{field: value + "x"})
                    result = self.collect()
                    changes = {row["finding"] for row in rows(result["ledger-diff.csv"])}
                    if field in ("app", "lock_path", "package", "version"):
                        self.assertEqual(changes, {"absent-from-ledger", "outside-observed-graph"})
                    else:
                        self.assertEqual(changes, {field + "-differs"})
                    self.assertNotEqual(strict(result["summary.json"])["coverage"]["ledgerDiff"], {})
            self.files[path] = original

    def test_one_missing_or_invalid_file_never_falls_back(self):
        for kind, path in CURRENT.items():
            original = self.files.pop(path)
            header, body = original.split(b"\n", 1)
            for sample, code in ((None, "missing"), (header + b"\n", "empty"), (b"", "malformed"),
                                 (b"extra," + original, "malformed"), (original + b"\xff", "malformed"),
                                 (original + b'open,"quote', "malformed"), (original + b"a,b\n", "malformed"),
                                 (original + body, "duplicate")):
                with self.subTest(kind=kind, code=code):
                    if sample is not None:
                        self.files[path] = sample
                    result = self.collect()
                    coverage = strict(result["summary.json"])["coverage"]
                    self.assertTrue(coverage["checks"]["currentLedgers"]["collectionGaps"])
                    self.assertTrue(any(gap.startswith(code + "-current-ledger") for gap in coverage["gaps"]))
                    self.assertEqual(result["historical-ledger-diff.csv"], self.legacy["ledger-diff.csv"])
            self.files[path] = original

    def test_matching_copies_do_not_mask_missing_metadata_or_evidence(self):
        (self.cache / "a/1.0.0/a.nuspec").unlink()
        self.files[CURRENT["nuget"]] = self.collect()["nuget-observed.csv"]
        result = self.collect()
        self.assertEqual(rows(result["ledger-diff.csv"]), [])
        coverage = strict(result["summary.json"])["coverage"]
        self.assertIn("incomplete-ledger-metadata", coverage["gaps"])
        self.assertIn("nuget-license-unresolved", coverage["gaps"])
        self.assertIn(CURRENT["nuget"], coverage["checks"]["nugetObservedCopies"])
        del self.files["src/A/packages.lock.json"]
        result = self.collect()
        coverage = strict(result["summary.json"])["coverage"]
        self.assertIn("nuget-graph-unverified", coverage["gaps"])
        self.assertFalse(coverage["checks"]["dependencyGraph"]["complete"])
        self.assertIn("nuget/outside-observed-graph", coverage["ledgerDiff"])
        self.assertIn("nuget/projects-differs", coverage["ledgerDiff"])

    def test_no_observed_graph_and_corrupt_history_remain_visible(self):
        del self.files["src/A/packages.lock.json"], self.files["src/B/packages.lock.json"]
        history = "licenses/nuget-licenses.csv"
        self.files[history] += self.files[history].split("\n", 1)[1].replace("Old", "OLD")
        del self.files["licenses/npm-licenses.csv"]
        result = self.collect()
        coverage = strict(result["summary.json"])["coverage"]
        self.assertIn("duplicate-historical-ledger-entry", coverage["gaps"])
        self.assertIn("missing-historical-ledger", coverage["gaps"])
        self.assertIn("missing-observation", coverage["gaps"])
        self.assertEqual(coverage["ledgerDiff"]["nuget/outside-observed-graph"], 2)
        self.assertNotIn("nuget-observed.csv", result)

    def test_conflicting_occurrences_cannot_be_hidden_by_an_aggregate(self):
        path = "src/A/packages.lock.json"
        lock = strict(self.files[path])
        del lock["dependencies"]["net11.0"]["B"]["contentHash"]
        self.files[path] = encode(lock)
        result = self.collect()
        self.assertEqual(rows(result["ledger-diff.csv"]), [])
        self.assertIn("conflicting-nuget-metadata", strict(result["summary.json"])["coverage"]["gaps"])
        self.assertEqual({row["hash_comparison"] for row in rows(result["metadata.csv"]) if row["name"] == "B"},
                         {"no-expected-hash", "matches-contentHash"})

    def test_file_declaration_and_missing_cache_license(self):
        directory = self.cache / "a/1.0.0"
        spec = directory / "a.nuspec"
        spec.write_bytes(spec.read_bytes().replace(b'"expression">MIT', b'"file">terms.txt'))
        self.files["licenses/packages/A/1.0.0/terms.txt"] = b"Terms"
        license_file = directory / "terms.txt"
        license_file.write_bytes(b"Terms")
        self.files[CURRENT["nuget"]] = self.collect()["nuget-observed.csv"]
        result = self.collect()
        self.assertEqual(rows(result["ledger-diff.csv"]), [])
        self.assertIn("license-file-review", strict(result["summary.json"])["coverage"]["gaps"])
        self.assertEqual(rows(result["nuget-observed.csv"])[0]["license_sha256"], sha(b"Terms"))
        license_file.unlink()
        result = self.collect()
        coverage = strict(result["summary.json"])["coverage"]
        self.assertEqual(coverage["ledgerDiff"], {"nuget/license_sha256-differs": 1})
        self.assertIn("missing-package-license-file", coverage["gaps"])
        self.assertIn("incomplete-ledger-metadata", coverage["gaps"])

    def test_rehashed_diff_cannot_disagree_with_its_summary(self):
        result = self.collect()
        for path in ("ledger-diff.csv", "historical-ledger-diff.csv"):
            raw = result[path] + b"npm,extra,demo,example,1.0.0,node_modules/example\n"
            summary = strict(result["summary.json"])
            summary["files"][path] = {"bytes": len(raw), "sha256": sha(raw)}
            with self.assertRaisesRegex(ValueError, "ledger diff coverage"):
                validate({**result, path: raw, "summary.json": encode(summary)})

    def test_checkpoint_cannot_replace_final_gap_count(self):
        result = self.collect()
        summary = strict(result["summary.json"])
        coverage = summary["coverage"]
        coverage["checks"]["currentLedgers"]["collectionGaps"] = coverage["gapStages"]["throughLedgerComparison"]
        with self.assertRaisesRegex(ValueError, "invalid ledger gap count"):
            validate({**result, "summary.json": encode(summary)})

    def test_provenance_alone_blocks_record_and_replay_with_or_without_current_snapshots(self):
        for active in (True, False):
            with self.subTest(active=active):
                if not active:
                    for path in CURRENT.values():
                        del self.files[path]
                self.assert_cli_incomplete("2 gap rows", "comparison accounts for 0, provenance for 2",
                                           active=active)

    def test_cli_records_and_replays_drift_or_incomplete_evidence_with_nonzero_status(self):
        # Isolate the comparison by satisfying the synthetic primary repository's notice checks.
        self.files["LICENSE"] = ("Copyright fullstackhero. Permission is hereby granted, free of charge. "
                                 "This permission notice. Copies or substantial portions. "
                                 "Without warranty of any kind. Dealings in the software.")
        original = self.files[CURRENT["npm"]]
        for snapshot, differences, gaps in ((replace(original, integrity="changed"), 1, 0),
                                            (original + original.split(b"\n", 1)[1], 0, 1)):
            with self.subTest(differences=differences, gaps=gaps):
                self.files[CURRENT["npm"]] = snapshot
                self.assert_cli_incomplete(f"Current differences {differences}", f"contains {gaps} gap row",
                                           f"comparison accounts for {gaps}, provenance for 0")

    def assert_cli_incomplete(self, *diagnostics, active=True):
        tree = mock_tree(self.files)
        with TemporaryDirectory() as folder, patch("audit.Tree.load", return_value=tree), \
                patch("audit.git", return_value=BASE.encode()):
            args = ["audit.py", "--repo", ".", "--commit", tree.commit, "--out", folder, "--cache", str(self.cache)]
            for flags in ([], ["--check"]):
                errors = io.StringIO()
                with patch.object(sys, "argv", args + flags), contextlib.redirect_stderr(errors), \
                        contextlib.redirect_stdout(io.StringIO()), self.assertRaises(SystemExit) as failure:
                    main()
                self.assertEqual(failure.exception.code, 2)
                self.assertIn("License ledger review incomplete", errors.getvalue())
                for diagnostic in diagnostics:
                    self.assertIn(diagnostic, errors.getvalue())
                self.assertNotIn("Dependency graph incomplete", errors.getvalue())
                self.assertEqual((Path(folder) / tree.commit / "historical-ledger-diff.csv").is_file(), active)
