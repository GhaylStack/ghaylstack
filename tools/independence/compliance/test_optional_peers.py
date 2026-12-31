"""Synthetic lock observations and read-only optional peer replay controls."""
from __future__ import annotations

from contextlib import redirect_stderr
import io
import stat
from types import SimpleNamespace
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import inspect_optional_peers as peers
from audit import deliver, validate
from graph import DEPENDENCY_EVIDENCE
from javascript import resolve
from model import encode, sha, strict
from test_compliance import mock_tree
from test_graph import evidence, inventory, replacement, rows, stats, synthetic_documents

LOCK = "clients/demo/package-lock.json"
MANIFEST = "clients/demo/package.json"
OUTER = "node_modules/@scope/outer"
PLUGIN = OUTER + "/node_modules/@scope/plugin"
BARE = "node_modules/bare"
SHARED = "node_modules/shared"
PRIVATE = PLUGIN + "/node_modules/shared"
ONLY = PLUGIN + "/node_modules/private"


def fixture():
    def package(**fields):
        return {"version": "1.0.0", "license": "MIT", "integrity": "sha512-" + "A" * 86 + "==",
                "resolved": "https://registry.npmjs.org/example/-/example-1.0.0.tgz", **fields}

    return {
        "": {"name": "demo", "dependencies": {"@scope/outer": "1", "bare": "1"}},
        OUTER: package(dependencies={"@scope/plugin": "1"}),
        PLUGIN: package(dependencies={"shared": "2", "private": "1", "other": "=1.0.0"},
                        peerDependencies={"shared": "1", "private": "^8.12.0", "other": "1"},
                        peerDependenciesMeta={"private": {"optional": True}, "other": {"optional": True}}),
        BARE: package(peerDependencies={"@alias/native": "npm:@name/native@1"},
                      peerDependenciesMeta={"@alias/native": {"optional": True}}),
        SHARED: package(), PRIVATE: package(version="2.0.0"), ONLY: package(), "node_modules/other": package(),
    }


def inputs(packages):
    tree = mock_tree({MANIFEST: encode(packages[""]), LOCK: encode({"lockfileVersion": 3, "packages": packages}),
                      "Dockerfile": "FROM sample:1.0\n"})
    return tree, inventory(tree)


def diagnostic(tree, files):
    return strict(peers.diagnose(tree, files, sha(files["summary.json"])))


class OptionalPeerTests(unittest.TestCase):
    def test_scoped_lookup_distinguishes_private_copies_ordinary_and_optional_requests(self):
        tree, files = inputs(fixture())
        data = diagnostic(tree, files)
        lock, = data["locks"]
        self.assertEqual((lock["path"], lock["sha256"], lock["manifestSha256"]),
                         (LOCK, sha(tree.files[LOCK]), sha(tree.files[MANIFEST])))
        self.assertEqual(data["requestsByRelation"], {
            "dependencies": {"selected": 6, "absent": 0}, "peerDependencies": {"selected": 1, "absent": 0},
            "peerDependencies-optional": {"selected": 1, "absent": 2}})
        plugin, bare = lock["parents"]
        refs = {r["location"]: r["ref"] for r in rows(files, "licenses")}
        self.assertEqual((plugin["parent"], bare["parent"]), (refs[PLUGIN], refs[BARE]))
        requests = {(r["group"], r["key"]): r for r in plugin["requests"]}
        self.assertEqual(len(requests), 6)
        self.assertEqual(requests["dependencies", "shared"]["lookup"], [PRIVATE])
        self.assertEqual(requests["dependencies", "shared"]["selected"]["version"], "2.0.0")
        self.assertEqual(requests["peerDependencies", "shared"]["selected"]["ref"], refs[SHARED])
        self.assertFalse(requests["peerDependencies", "shared"]["optional"])
        self.assertEqual(requests["dependencies", "other"]["requirement"], "=1.0.0")
        self.assertEqual(requests["peerDependencies", "private"], {
            "group": "peerDependencies", "key": "private", "requirement": "^8.12.0", "optional": True,
            "lookup": [OUTER + "/node_modules/private", "node_modules/private"], "selected": None})
        targets = (PRIVATE, ONLY, SHARED, "node_modules/other")
        self.assertEqual(plugin["lockTargets"], sorted(refs[path] for path in targets))
        self.assertEqual(bare["lockTargets"], [])
        self.assertEqual(bare["requests"][0]["lookup"], ["node_modules/@alias/native"])
        self.assertEqual(bare["requests"][0]["requirement"], "npm:@name/native@1")
        self.assertEqual(data, diagnostic(tree, files))

    def test_relative_sources_cannot_enter_the_published_request_list(self):
        for raw in ["../local/item", "npm:../local/item", "npm:@scope/../local", "/local/item",
                    "file:./artifact.tgz", "repo/example", "npm://user@example.invalid/project"]:
            with self.subTest(raw=raw):
                packages = fixture()
                packages[BARE]["peerDependencies"]["@alias/native"] = raw
                doc = diagnostic(*inputs(packages))
                entry = doc["locks"][0]["parents"][1]["requests"][0]
                self.assertEqual(entry["requirement"], "source-reference-sha256-" + sha(raw.encode()))
                self.assertNotIn(raw, encode(doc).decode())

    def test_only_an_explicit_registry_archive_can_support_a_parent(self):
        for suffix in ["", "../x/-/bad.tgz", "other", "pkg/-/pkg.tgz?private=value",
                       "pkg/-/pkg.tgz#ref", "pkg/-/..", "%2e%2e/pkg/-/bad.tgz"]:
            with self.subTest(suffix=suffix):
                packages = fixture()
                packages[BARE]["resolved"] = "https://registry.npmjs.org/" + suffix
                data = diagnostic(*inputs(packages))
                self.assertEqual([p["location"] for p in data["locks"][0]["parents"]], [PLUGIN])

    def test_evidence_with_a_reparse_parent_or_leaf_is_rejected_before_reading(self):
        with TemporaryDirectory() as temp:
            folder = Path(temp) / "observations"
            folder.mkdir()
            marker = folder / "summary.json"
            marker.write_bytes(b"{}")
            report = folder / "result.json"
            report.write_bytes(b"ok")
            self.assertEqual(peers.ordinary(report), report)
            real_lstat = Path.lstat
            for blocked, read in [
                (Path(temp), lambda: peers.read_observation(folder, sha(b"{}"))),
                (folder, lambda: peers.ordinary(report)),
                (marker, lambda: peers.read_observation(folder, sha(b"{}"))),
                (report, lambda: peers.ordinary(report)),
            ]:
                def observe(path):
                    value = real_lstat(path)
                    if path != blocked:
                        return value
                    return SimpleNamespace(st_mode=value.st_mode,
                                           st_file_attributes=stat.FILE_ATTRIBUTE_REPARSE_POINT)

                with self.subTest(blocked=blocked), patch.object(Path, "lstat", observe):
                    with self.assertRaisesRegex(ValueError, "linked input"):
                        read()

    def test_complex_source_requests_retain_only_the_ledger_digest(self):
        packages = fixture()
        request = "npm:@name/native@1 || 2"
        packages[BARE]["peerDependencies"]["@alias/native"] = request
        tree, files = inputs(packages)
        doc = diagnostic(tree, files)
        redacted = "source-reference-sha256-" + sha(request.encode())
        self.assertEqual(doc["locks"][0]["parents"][1]["requests"][0]["requirement"], redacted)
        self.assertIn(redacted.encode(), files["edges.csv"])
        self.assertNotIn(request.encode(), encode(doc))

    def test_all_request_digest_includes_ordinary_parents_without_repeating_them(self):
        packages = fixture()
        original = diagnostic(*inputs(packages))
        packages[OUTER]["dependencies"]["@scope/plugin"] = "^1.0.0"
        changed = diagnostic(*inputs(packages))
        self.assertEqual(original["locks"][0]["parents"], changed["locks"][0]["parents"])
        self.assertNotEqual(original["allRequestsSha256"], changed["allRequestsSha256"])

    def test_mixed_missing_required_or_nonpeer_requests_and_unverified_occurrences_stay_out(self):
        for location, change in (
            (PLUGIN, {"peerDependenciesMeta": {"other": {"optional": True}}}),
            (PLUGIN, {"dependencies": {"missing": "1"}}),
            (PLUGIN, {"optionalDependencies": {"absent": "2"}}),
            (PLUGIN, {"version": "UNKNOWN"}), (SHARED, {"version": ""}),
            (PLUGIN, {"integrity": ""}), (ONLY, {"resolved": "https://unknown.invalid/example.tgz"}),
            (OUTER, {"dependencies": {}}),
        ):
            with self.subTest(location=location, change=change):
                packages = fixture()
                packages[location].update(change)
                data = diagnostic(*inputs(packages))
                self.assertEqual([p["location"] for p in data["locks"][0]["parents"]], [BARE])

    def test_untyped_optionality_missing_ancestor_or_manifest_drift_fail_closed(self):
        for invalid in ("flag", "ancestor", "manifest", "key", "requirement"):
            packages = fixture()
            if invalid == "flag":
                packages[PLUGIN]["peerDependenciesMeta"]["private"]["optional"] = "true"
            elif invalid == "ancestor":
                del packages[OUTER]
            elif invalid == "key":
                packages[PLUGIN]["peerDependencies"]["../outside"] = "1"
            elif invalid == "requirement":
                packages[PLUGIN]["peerDependencies"]["private"] = "UNKNOWN"
            tree, files = inputs(packages)
            if invalid == "manifest":
                tree = mock_tree({**tree.files, MANIFEST: encode({"name": "changed"})})
                files = inventory(tree)
            with self.subTest(invalid=invalid), self.assertRaises(ValueError):
                diagnostic(tree, files)

    def test_independent_lookup_detects_wrong_selection_even_when_the_collector_replays(self):
        def wrong_slot(packages, loc, name, peer=False):
            if peer and loc == PLUGIN and name == "shared":
                return PRIVATE
            return resolve(packages, loc, name, peer)

        with patch("javascript.resolve", side_effect=wrong_slot):
            tree, files = inputs(fixture())
            validate(files)
            with self.assertRaisesRegex(ValueError, "lookup walk"):
                diagnostic(tree, files)

    def test_pin_source_changes_and_rehashed_ledger_drift_are_detected(self):
        tree, files = inputs(fixture())
        with self.assertRaisesRegex(ValueError, "pin"):
            peers.diagnose(tree, files, "0" * 64)
        for path in (LOCK, MANIFEST):
            edited = mock_tree({**tree.files, path: tree.files[path] + b" "})
            with self.subTest(path=path), self.assertRaisesRegex(ValueError, "Git inventory"):
                diagnostic(edited, files)
        for key, before, after in (("edges.csv", b"^8.12.0", b"^9.0.0"),
                                   ("licenses.csv", PLUGIN.encode(), b"node_modules/forged"),
                                   ("npm-observed.csv", b"MIT", b"ISC")):
            edited = replacement(files, key, files[key].replace(before, after))
            with self.subTest(key=key), self.assertRaisesRegex(ValueError, "drift"):
                diagnostic(tree, edited)

    def test_no_effect_on_original_incomplete_graph_container_or_gate(self):
        tree, files = inputs(fixture())
        original = dict(files)
        data = diagnostic(tree, files)
        self.assertEqual(files, original)
        validate(files)
        self.assertEqual(stats(files)["states"]["unverified"], 1)
        self.assertEqual(stats(files)["states"]["unresolved"], 2)
        self.assertFalse(stats(files)["complete"])
        self.assertIn(b"container-build-unverified", files["gaps.csv"])
        self.assertEqual(len(strict(files[DEPENDENCY_EVIDENCE])["incompleteSets"]), 3)
        bom = strict(files["sbom.cdx.json"])
        self.assertEqual(bom["compositions"][0]["aggregate"], "incomplete")
        refs = {p["parent"] for p in data["locks"][0]["parents"]}
        self.assertTrue(refs.isdisjoint(r["ref"] for r in bom["dependencies"]))
        with self.assertRaisesRegex(evidence.Incomplete, "incomplete dependency graph"):
            evidence.validate_bom(*synthetic_documents(bom))

    def test_cli_check_rejects_missing_parent_lookup_or_target_and_preserves_inputs(self):
        tree, files = inputs(fixture())
        with TemporaryDirectory() as temp, patch.object(peers.Tree, "load", return_value=tree):
            folder, path = Path(temp) / "observation", Path(temp) / "diagnostic.json"
            deliver(folder, files, False)
            args = ["inspect_optional_peers.py", "--repo", ".", "--commit", tree.commit, "--observation",
                    str(folder), "--summary-sha256", sha(files["summary.json"]), "--check", str(path)]
            with patch.object(sys, "argv", args), redirect_stderr(io.StringIO()):
                for removed in (None, "parent", "lookup", "target"):
                    doc = diagnostic(tree, files)
                    parents = doc["locks"][0]["parents"]
                    if removed == "parent":
                        parents.pop()
                    if removed == "lookup":
                        missing = next(r for r in parents[0]["requests"] if r["selected"] is None)
                        missing["lookup"].pop()
                    if removed == "target":
                        parents[0]["lockTargets"].pop()
                    path.write_bytes(encode(doc, pretty=True))
                    with self.subTest(removed=removed):
                        self.assertEqual(peers.main(), 2 if removed else 0)
            deliver(folder, files, True)


if __name__ == "__main__":
    unittest.main()
