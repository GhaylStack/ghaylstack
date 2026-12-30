"""Offline regressions. Use synthetic packages only, and never run project scripts."""
from __future__ import annotations

import base64
import io
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from zipfile import ZipFile

from audit import deliver, generate, validate
from dotnet import Metadata, compare_inputs, dotnet, load_restore
from javascript import npm, resolve
from model import BASE, MAIN, NAMES, Report, Tree, encode, read_pins, sha, sri, strict
from provenance import classify, mit, provenance
from packages import compare, members, packages


def mock_tree(files):
    blobs = {p: text.encode() if isinstance(text, str) else text for p, text in files.items()}
    entries = {p: ("100644", sha(blob)[:40]) for p, blob in blobs.items()}
    return Tree(MAIN, "b" * 40, "a" * 40, entries, blobs)


def sample_npm():
    root = {"name": "sample", "dependencies": {"@scope/app": "1.0.0"}, "devDependencies": {"tool": "1.0.0"}}
    a = {"license": "MIT", "version": "1.0.0", "integrity": "sha512-" + base64.b64encode(bytes(64)).decode()}
    graph = {
        "": root,
        "node_modules/@scope/app": {**a, "dependencies": {"util": "2"}, "peerDependencies": {"shared": "*"},
                                    "optionalDependencies": {"uninstalled": "2"}},
        "node_modules/@scope/app/node_modules/util": {**a, "version": "2.0.0", "inBundle": True, "integrity": ""},
        "node_modules/shared": a,
        "node_modules/tool": {**a, "dev": True, "dependencies": {"util": "1"}},
        "node_modules/util": a,
    }
    return mock_tree({"clients/demo/package.json": encode(root),
                      "clients/demo/package-lock.json": encode({"lockfileVersion": 3, "packages": graph})})


class CompositionTests(unittest.TestCase):
    def test_plural_notices_in_source_history_and_template(self):
        name = "THIRD-PARTY-NOTICES.md"
        prior = b"Original contribution notice\n"
        content = b"Revised distribution notes\n\n" + prior
        files = {
            name: content, "NOTICE": "Root attribution", "src/vendor/Notices.txt": "Vendor notice",
            "src/NoticesBuilder.cs": "Unrelated source", "src/AddTenantExpiryNotices.Designer.cs": "Generated code",
            "templates/content-files.txt": name + "\nNOTICE\nsrc/vendor/Notices.txt\n",
            ".template.config/template.json": encode({"sources": [{"copyOnly": [name, "NOTICE"]}]}),
        }
        report = Report(mock_tree(files))
        provenance(report, mock_tree({name: prior}))
        self.assertEqual({row[0] for row in report.rows["notices"]},
                         {name, "NOTICE", "src/vendor/Notices.txt"})
        self.assertIn(f"{name},changed,{sha(prior)},{sha(content)}".encode(),
                      report.extra["notice-comparison.csv"])
        self.assertIn(f"{name},1,1,{sha(content)}".encode(), report.extra["template-notices.csv"])
        self.assertNotIn(("baseline-notice-change", name), {tuple(row[:2]) for row in report.rows["gaps"]})

    def test_distribution_supplement_must_preserve_historical_notice(self):
        name = "THIRD-PARTY-NOTICES.md"
        prior = mock_tree({name: "Author A\nAuthor B\n"})
        for remaining, expected in (({}, "baseline-notice-removed"),
                                    ({name: "New supplement\nAuthor A\n"}, "baseline-notice-change")):
            with self.subTest(expected=expected):
                report = Report(mock_tree(remaining))
                provenance(report, prior)
                self.assertIn((expected, name), {tuple(row[:2]) for row in report.rows["gaps"]})

    def test_missing_third_party_notice_in_template_is_reported(self):
        name = "THIRD-PARTY-NOTICES.md"
        report = Report(mock_tree({
            name: "Attribution", "templates/content-files.txt": "",
            ".template.config/template.json": encode({"sources": [{"copyOnly": [name]}]}),
        }))
        provenance(report, None)
        self.assertIn(("notice-outside-template", name), {tuple(row[:2]) for row in report.rows["gaps"]})

    def test_archive_paths_and_duplicate_aliases(self):
        for paths in [("../file",), ("a%2fb", "a/b"), ("README", "readme"), ("file",)]:
            content = io.BytesIO()
            with ZipFile(content, "w") as z:
                for path in paths:
                    z.writestr(path, b"sample")
            if paths == ("file",):
                self.assertEqual(members(content.getvalue()), {"file": b"sample"})
            else:
                with self.assertRaises(ValueError):
                    members(content.getvalue())
        self.assertEqual(compare(b"abc\r\n", b"abc\n"), "crlf-only")
        self.assertEqual(compare(b"abc\0\r\n", b"abc\0\n"), "different")

    def test_archive_manifest_target_mismatch(self):
        report = Report(sample_npm())
        with TemporaryDirectory() as tmp:
            folder = Path(tmp)
            (folder / "manifest.json").write_bytes(encode({"subject": "c" * 40, "tree": report.t.tree}))
            with self.assertRaisesRegex(ValueError, "wrong package subject"):
                packages(report, folder, None)

    def test_scope_and_exact_public_pins(self):
        with TemporaryDirectory() as tmp:
            file = Path(tmp) / "pins.json"
            pins = [{"repository_full_name": "GhaylStack/" + k, "commit": BASE, "visibility": "public"}
                    for k in sorted(NAMES)]
            file.write_bytes(encode(pins))
            self.assertEqual(len(read_pins(file)), 15)
            for changed in [pins[1:], pins + [pins[1]],
                            [dict(pins[0], visibility="other"), *pins[1:]],
                            [dict(pins[0], repository_full_name="GhaylStack/unlisted"), *pins[1:]]]:
                file.write_bytes(encode(changed))
                with self.assertRaises(ValueError):
                    read_pins(file)

    def test_reject_ambiguous_inputs(self):
        with self.assertRaises(ValueError):
            strict('{"pkg":1,"pkg":2}')
        with self.assertRaises(ValueError):
            strict('{"bad":NaN}')
        with self.assertRaises(ValueError):
            sri("sha512-YQ==")

    def test_nested_scoped_optional_and_peer_lock_edges(self):
        tree = sample_npm()
        report = Report(tree)
        npm(report)
        data = report.coverage()
        self.assertEqual(data["observations"]["npmDirectOccurrences"], 2)
        self.assertEqual(data["observations"]["npmTransitiveOccurrences"], 3)
        self.assertEqual(data["observations"]["npmBundledWithoutOwnHash"], 1)
        self.assertEqual(data["observations"]["absentOptionalNpmEdges"], 1)
        self.assertFalse(report.rows["gaps"])
        by_ref = {r[0]: r for r in report.rows["licenses"]}
        deps = [(by_ref[x[1]][2], by_ref[x[2]][2:4]) for x in report.rows["edges"]
                if x[2] and x[3] == "dependencies"]
        self.assertIn(("@scope/app", ("util", "2.0.0")), deps)
        self.assertIn(("tool", ("util", "1.0.0")), deps)
        self.assertEqual(resolve({"node_modules/@scope/app/node_modules/shared": {},
                                  "node_modules/shared": {}}, "node_modules/@scope/app", "shared", peer=True),
                         "node_modules/shared")

    def test_bad_manifest_and_missing_required_dependency(self):
        tree = sample_npm()
        path = "clients/demo/package-lock.json"
        data = strict(tree.files[path])
        data["packages"][""]["dependencies"]["legacy"] = "npm:fullstackhero@1"
        tree.files[path] = encode(data)
        report = Report(tree)
        npm(report)
        self.assertEqual(set(item[0] for item in report.rows["gaps"]),
                         {"npm-manifest-lock-drift", "missing-npm-edge"})
        self.assertIn("npm-edge", report.coverage()["legacyMarkers"])

    def test_grant_and_opaque_asset_handling(self):
        self.assertFalse(mit("MIT License Copyright fullstackhero"))
        self.assertEqual(classify("image.png", b"MZ\0\0"), "binary")
        self.assertEqual(classify("document.txt", b"PK\x03\x04"), "archive")
        self.assertEqual(classify("font.woff2", b"version https://git-lfs.github.com/spec/v1"), "lfs-pointer")
        self.assertEqual(classify("Old.Designer.cs", b""), "generated")
        self.assertEqual(classify("x.woff2", b"abc"), "font")

    def test_vendor_hash_delta_requires_marker(self):
        prefix = "src/ThirdParty/Finbuckle/"
        files = {prefix + "src/Code.cs": "// Copyright publisher\n",
                 prefix + "SOURCE-SHA256.txt": "a" * 64 + "  src/Code.cs\n"}
        r = Report(mock_tree(files))
        provenance(r, mock_tree({"LICENSE": "Old terms"}))
        self.assertIn("changed-without-marker", r.coverage()["gaps"])
        self.assertIn("baseline-notice-removed", r.coverage()["gaps"])

    def test_nuget_no_guessed_resolution_and_input_drift(self):
        source = b'<Project><ItemGroup><PackageReference Include="A" Version="1.2.0" /></ItemGroup></Project>\n'
        report = Report(mock_tree({"src/A.csproj": source}))
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "src").mkdir()
            file = root / "src/A.csproj"
            file.write_bytes(source.replace(b"\n", b"\r\n"))
            self.assertTrue(compare_inputs(Report(report.t), root))
            file.write_bytes(source.replace(b"1.2", b"1.3"))
            dotnet(report, root)
        self.assertEqual(report.rows["restores"][0][1], "input-drift")
        self.assertEqual(report.rows["licenses"][-1][6], "declared")
        self.assertEqual(report.counts["srcPackageIdentities"], 0)

    def test_restore_spec_root_and_request_identity(self):
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            p = "src/A.csproj"
            obj = root / "src/obj"
            obj.mkdir(parents=True)
            origin = str(root / "logical-alias" / p)
            project = {"restore": {"projectPath": origin, "frameworks": {"net11.0": {}}},
                       "frameworks": {"net11.0": {"dependencies": {"A": {"target": "Package",
                                                                        "version": "[1.0.0, )"}}}}}
            assets = obj / "project.assets.json"
            data = {"project": project, "targets": {"net11.0": {}}, "libraries": {}}
            assets.write_bytes(encode(data))
            spec = obj / "A.csproj.nuget.dgspec.json"
            spec.write_bytes(encode({"projects": {origin: project}}))
            result = load_restore(root, p, {p: {"A": "1.0.0"}}, {p: set()}, {p: {}})
            self.assertEqual(result[1], "matched-relocated-spec")
            self.assertEqual(load_restore(root, p, {p: {"A": "2.0.0"}}, {p: set()}, {p: {}})[1],
                             "requested-version-mismatch")
            spec.write_bytes(encode({"projects": {origin: {}}}))
            self.assertEqual(load_restore(root, p, {}, {}, {})[1], "restore-spec-mismatch")

    def test_nuget_lock_direct_and_transitive(self):
        graph = {"A": {"type": "Direct", "resolved": "1.0.0", "dependencies": {"FSH.Library": "2.0.0"}},
                 "FSH.Library": {"type": "Transitive", "resolved": "2.0.0"}}
        report = Report(mock_tree({
            "src/A.csproj": '<Project><ItemGroup><PackageReference Include="A" /></ItemGroup></Project>',
            "src/packages.lock.json": encode({"version": 2, "dependencies": {"net11.0": graph}})}))
        dotnet(report)
        self.assertEqual(report.counts["srcPackageIdentities"], 2)
        self.assertEqual(report.counts["nugetDirectOccurrences"], 1)
        self.assertEqual(report.counts["nugetTransitiveOccurrences"], 1)
        self.assertIn("dependency-transitive", report.coverage()["legacyMarkers"])

    def test_project_reference_retains_consumer_resolution(self):
        files = {"src/Shared/Shared.csproj":
                 "<Project><PropertyGroup><AssemblyName>Example.Shared</AssemblyName></PropertyGroup></Project>"}
        for i in (1, 2):
            base = f"src/App{i}/"
            version = f"{i}.0.0"
            files[base + f"App{i}.csproj"] = (
                '<Project><ItemGroup><ProjectReference Include="../Shared/Shared.csproj"/></ItemGroup></Project>')
            graph = {"Example.Shared": {"type": "Project", "dependencies": {"Library": version}},
                     "Library": {"type": "Transitive", "resolved": version}}
            files[base + "packages.lock.json"] = encode({"version": 2, "dependencies": {"net11.0": graph}})
        report = Report(mock_tree(files))
        dotnet(report)
        nested = [r for r in report.rows["licenses"] if r[1] == "local-project"]
        self.assertEqual(len(nested), 2)
        self.assertEqual(len({r[0] for r in nested}), 2)
        for row in nested:
            self.assertEqual(len(report.depends[row[0]]), 1)
            self.assertIn(row[0], {r[2] for r in report.rows["edges"] if r[3] == "project-reference"})

    def test_cache_identity_and_content_hash(self):
        with TemporaryDirectory() as tmp:
            report = Report(sample_npm())
            folder = Path(tmp) / "a/1.0.0"
            folder.mkdir(parents=True)
            (folder / "a.nuspec").write_bytes(
                b'<package><metadata><id>A</id><version>1.0.0+build</version>'
                b'<license type="expression">MIT</license></metadata></package>')
            (folder / ".nupkg.metadata").write_bytes(encode({"contentHash": "match"}))
            meta = Metadata(report, Path(tmp), {})
            self.assertEqual(meta.lookup("A", "1.0.0", "match")[0], "MIT")
            self.assertEqual(meta.lookup("A", "1.0.0", "other")[0], "")
            self.assertIn("metadata-hash-disagrees", report.coverage()["gaps"])

    def test_replay_and_tamper(self):
        tree = sample_npm()
        produced = generate(tree, None, None, None)
        self.assertEqual(produced, generate(tree, None, None, None))
        with TemporaryDirectory() as tmp:
            out = Path(tmp) / "evidence"
            deliver(out, produced, False)
            deliver(out, produced, True)
            with self.assertRaises(ValueError):
                deliver(out, produced, False)
            (out / "edges.csv").write_bytes(b"")
            with self.assertRaises(ValueError):
                deliver(out, produced, True)
        bom = strict(produced["sbom.cdx.json"])
        bom["dependencies"][0]["dependsOn"].append("unknown")
        produced["sbom.cdx.json"] = raw = encode(bom)
        summary = strict(produced["summary.json"])
        summary["files"]["sbom.cdx.json"] = {"bytes": len(raw), "sha256": sha(raw)}
        produced["summary.json"] = encode(summary)
        with self.assertRaisesRegex(ValueError, "invalid dependency"):
            validate(produced)


if __name__ == "__main__":
    unittest.main()
