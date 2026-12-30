"""Synthetic, offline dependency producer and verifier regressions."""
from __future__ import annotations

import contextlib
from collections import Counter
import csv
import io
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

from audit import generate, main, validate
from dotnet import load_restore, nuget_graph
from graph import DEPENDENCY_EVIDENCE, Inventory
from model import encode, sha, strict
from packages import CLI, cli_graph
from test_compliance import mock_tree, sample_npm

# Exercise the existing verifier without invoking a gate or issuing any evidence.
with patch.object(sys, "path", [str(Path(__file__).resolve().parents[1] / "gate"), *sys.path]):
    import evidence


def rows(files, name):
    return list(csv.DictReader(io.StringIO(files[name + ".csv"].decode())))


def stats(files):
    return strict(files["summary.json"])["coverage"]["checks"]["dependencyGraph"]


def replacement(files, key, raw):
    summary = strict(files["summary.json"])
    summary["files"][key] = {"bytes": len(raw), "sha256": sha(raw)}
    return {**files, key: raw, "summary.json": encode(summary)}


def inventory(tree):
    return generate(tree, None, None, None)


def synthetic_documents(bom):
    """Test doubles for external schema and license reviews, confined to this synthetic fixture."""
    subject = [bom["metadata"]["component"], *bom["components"]]
    test_digest = sha(b"synthetic verifier fixture only")
    reviews = {node["bom-ref"]: {"license": "LicenseRef-SyntheticFixture", "record": test_digest,
                                 "compliant": True, "noticesPreserved": True} for node in subject}
    return ({"bom": bom, "schemaValidated": True, "validation": test_digest},
            {"components": reviews, "sbom": evidence.checksum(bom)})


class GraphTests(unittest.TestCase):
    def complete(self):
        root = {"name": "demo", "dependencies": {"sample": "1.0.0"}, "license": "MIT"}
        lock = {"lockfileVersion": 3, "packages": {
            "": root, "node_modules/sample": {"version": "1.0.0", "license": "MIT",
                                               "integrity": "sha256-" + "A" * 43 + "="}}}
        return mock_tree({"package.json": encode(root), "package-lock.json": encode(lock)})

    def test_complete_fixture_interoperates_with_unchanged_verifier(self):
        tree = self.complete()
        files = inventory(tree)
        bom = strict(files["sbom.cdx.json"])
        evidence.validate_bom(*synthetic_documents(bom))
        self.assertTrue(stats(files)["complete"])
        self.assertEqual(stats(files)["states"], {"leaf": 1, "observed": 2})
        self.assertEqual(len(bom["dependencies"]), 3)
        extra = strict(files[DEPENDENCY_EVIDENCE])
        self.assertEqual(extra["incompleteSets"], [])
        self.assertEqual(extra["rootReachability"], {
            "sbom": sorted(c["bom-ref"] for c in bom["components"]), "additionalVia": {}, "unreachable": []})
        self.assertEqual(next(r["version"] for r in rows(files, "licenses") if r["relation"] == "project"),
                         tree.commit)
        self.assertEqual(bom["compositions"][0]["aggregate"], "incomplete")
        bom["dependencies"] = [row for row in bom["dependencies"] if row["dependsOn"]]
        with self.assertRaisesRegex(evidence.Incomplete, "incomplete dependency graph"):
            evidence.validate_bom(*synthetic_documents(bom))
        with self.assertRaisesRegex(ValueError, "adjacency"):
            validate(replacement(files, "sbom.cdx.json", encode(bom)))

    def test_supplement_traces_partial_sets_through_cycles_and_shared_children(self):
        tree = self.complete()
        lock = strict(tree.files["package-lock.json"])
        packages = lock["packages"]
        package = dict(packages["node_modules/sample"])
        # The two requests for b are one known edge. Both a and b reach shared at the same depth.
        packages["node_modules/sample"].update(dependencies={"a": "1", "b": "1"},
                                              peerDependencies={"absent": "*", "b": "1"},
                                              peerDependenciesMeta={"absent": {"optional": True}})
        packages["node_modules/a"] = {**package, "dependencies": {"shared": "1"},
                                     "optionalDependencies": {"other": "*"}}
        packages["node_modules/b"] = {**package, "dependencies": {"shared": "1"}}
        packages["node_modules/shared"] = {**package, "dependencies": {"sample": "1", "tail": "1"}}
        packages["node_modules/tail"] = package
        packages["node_modules/orphan"] = {**package, "dependencies": {"orphan": "1"}}

        def collect(items):
            return inventory(mock_tree({**tree.files, "package-lock.json": json.dumps(dict(lock, packages=items)),
                                        "Dockerfile": "FROM unknown:1.0\n"}))

        files = collect(packages)
        data = strict(files[DEPENDENCY_EVIDENCE])
        refs = {r["name"]: r["ref"] for r in rows(files, "licenses") if r["ecosystem"] == "npm"}
        first, second = sorted([refs["a"], refs["b"]])
        partial = {entry["ref"]: entry for entry in data["incompleteSets"]}
        self.assertEqual(partial[refs["sample"]]["knownTargets"], [first, second])
        self.assertEqual(partial[refs["sample"]]["unresolvedByRelation"], {"peerDependencies-optional": 1})
        self.assertEqual(partial[refs["a"]]["knownTargets"], [refs["shared"]])
        external, = [row for row in partial.values() if row["status"] == "unverified"]
        self.assertNotIn("knownTargets", external)
        coverage = data["rootReachability"]
        self.assertEqual(coverage["additionalVia"], {first: refs["sample"], second: refs["sample"],
                         refs["shared"]: first, refs["tail"]: refs["shared"]})
        self.assertEqual(coverage["unreachable"], [refs["orphan"]])
        self.assertIn(refs["sample"], coverage["sbom"])
        self.assertIn(external["ref"], coverage["sbom"])
        self.assertFalse(stats(files)["complete"])
        dependencies = strict(files["sbom.cdx.json"])["dependencies"]
        self.assertTrue(partial.keys().isdisjoint(row["ref"] for row in dependencies))
        self.assertIn(b"records 3 distinct edges", files["opinion.md"])
        self.assertIn(b"reaches 4 additional components", files["opinion.md"])
        self.assertIn(b"outside all observed paths is 1", files["opinion.md"])
        self.assertEqual(collect(dict(reversed(packages.items())))[DEPENDENCY_EVIDENCE], files[DEPENDENCY_EVIDENCE])

    def test_unknown_targets_and_rehashed_supplement_changes_are_rejected(self):
        files = inventory(sample_npm())
        extra = strict(files[DEPENDENCY_EVIDENCE])
        partial, = extra["incompleteSets"]
        child = partial["knownTargets"][0]
        bad = files["edges.csv"].replace(child.encode(), b"unknown")
        with self.assertRaisesRegex(ValueError, "edge outside component inventory"):
            validate(replacement(files, "edges.csv", bad))
        for section, key, value in ((partial, "knownTargets", ["unknown"]), (partial, "status", "observed"),
                                    (partial, "unresolvedByRelation", {}),
                                    (extra["rootReachability"], "additionalVia", {})):
            with self.subTest(field=key), patch.dict(section, {key: value}), \
                    self.assertRaisesRegex(ValueError, "dependency supplement"):
                validate(replacement(files, DEPENDENCY_EVIDENCE, encode(extra, pretty=True)))
        summary = strict(files["summary.json"])
        del summary["files"][DEPENDENCY_EVIDENCE], files[DEPENDENCY_EVIDENCE]
        with self.assertRaisesRegex(ValueError, "dependency supplement"):
            validate({**files, "summary.json": encode(summary)})

    def test_unverified_root_keeps_observations_without_declaring_a_complete_set(self):
        files = inventory(mock_tree({**self.complete().files, "orphan/package-lock.json": "{}"}))
        extra = strict(files[DEPENDENCY_EVIDENCE])
        root = extra["root"]
        refs = {r["ecosystem"]: r["ref"] for r in rows(files, "licenses")}
        partial, = extra["incompleteSets"]
        self.assertEqual(partial["ref"], root)
        self.assertEqual(partial["status"], "unverified")
        self.assertEqual(partial["knownTargets"], [refs["npm-manifest"]])
        self.assertEqual(extra["rootReachability"], {"sbom": [], "unreachable": [], "additionalVia": {
            refs["npm-manifest"]: root, refs["npm"]: refs["npm-manifest"]}})
        self.assertFalse(stats(files)["complete"])

    def test_unresolved_optional_is_not_a_leaf_or_a_complete_partial_set(self):
        files = inventory(sample_npm())
        graph = stats(files)
        self.assertFalse(graph["complete"])
        self.assertEqual(graph["unresolvedRequests"], 1)
        self.assertGreater(graph["observedEdges"], graph["serializedEdges"])
        unresolved, = [r for r in rows(files, "adjacency") if r["status"] == "unresolved"]
        self.assertEqual(unresolved["observed_children"], "2")
        bom = strict(files["sbom.cdx.json"])
        self.assertNotIn(unresolved["ref"], {r["ref"] for r in bom["dependencies"]})
        self.assertTrue(any(r["parent"] == unresolved["ref"] and not r["child"] for r in rows(files, "edges")))
        with self.assertRaisesRegex(evidence.Incomplete, "incomplete dependency graph"):
            evidence.validate_bom(*synthetic_documents(bom))
        bom["dependencies"].append({"ref": unresolved["ref"], "dependsOn": []})
        with self.assertRaisesRegex(ValueError, "adjacency"):
            validate(replacement(files, "sbom.cdx.json", encode(bom)))

    def test_requests_parents_and_omitted_sets_have_distinct_populations(self):
        tree = sample_npm()
        path = "clients/demo/package-lock.json"
        lock = strict(tree.files[path])
        app = lock["packages"]["node_modules/@scope/app"]
        app["peerDependencies"].update({"a": "*", "b": "*", "c": "*", "required": "*"})
        app["peerDependenciesMeta"] = {name: {"optional": True} for name in ("a", "b", "c")}
        tool = lock["packages"]["node_modules/tool"]
        tool["peerDependencies"] = {"a": "*"}
        tool["peerDependenciesMeta"] = {"a": {"optional": True}}
        del tool["version"]  # Version takes precedence over requests in the adjacency status.
        files = inventory(mock_tree({**tree.files, path: encode(lock), "Dockerfile": "FROM example:1.0"}))
        graph = stats(files)
        self.assertEqual(graph["unresolvedRequests"], 6)
        self.assertEqual(graph["unresolvedParents"], 2)
        self.assertEqual(graph["unresolvedByRelation"], {
            "peerDependencies-optional": {"requests": 4, "parents": 2},
            "optionalDependencies-optional": {"requests": 1, "parents": 1},
            "peerDependencies": {"requests": 1, "parents": 1}})
        self.assertEqual(graph["missingAdjacencies"], 3)
        missing, = [entry for entry in strict(files[DEPENDENCY_EVIDENCE])["incompleteSets"]
                    if entry["status"] == "missing-version"]
        self.assertEqual(missing["unresolvedByRelation"], {"peerDependencies-optional": 1})
        self.assertEqual(len(missing["knownTargets"]), 1)
        self.assertEqual(graph["ids"] - graph["adjacencies"], 3)
        self.assertIn(b"3 (1 unresolved, 1 unverified, 1 missing a version)", files["opinion.md"])
        self.assertIn(b"4 optional npm peer requests across 2 distinct parents", files["opinion.md"])
        self.assertEqual(strict(files["summary.json"])["coverage"]["observations"]["absentOptionalNpmEdges"], 5)

    def test_stage_accounting_preserves_repeated_rows_and_late_findings(self):
        tree = mock_tree({**sample_npm().files, "clients/demo/app.config.ts": "export default {}",
                          "Dockerfile": "FROM sample:1.0\nRUN go get example.org/unknown@$VERSION\n"})

        def package_findings(report, *_):
            for _ in range(2):
                report.gap("cli-notice-review", "example", "separate-notice-missing")

        with patch("audit.packages", side_effect=package_findings):
            files = generate(tree, None, None, None, Path("synthetic"))
        counts = strict(files["summary.json"])["coverage"]
        self.assertEqual(counts["gapStages"], {"throughLedgerComparison": 1, "provenance": 3,
                         "buildInputs": 1, "localPackages": 2, "graphFinalization": 3})
        self.assertEqual(counts["tables"]["gaps"], 10)
        self.assertEqual(counts["gaps"]["cli-notice-review"], 2)
        staged = rows(files, "gap-stages")
        self.assertEqual(Counter(row.pop("stage") for row in staged), counts["gapStages"])
        self.assertEqual(staged, rows(files, "gaps"))
        self.assertIn(b"10 gap rows", files["opinion.md"])

    def test_missing_rehashed_or_reassigned_source_rows_fail_validation(self):
        files = inventory(sample_npm())
        staged, gaps, edges = (files[key + ".csv"] for key in ("gap-stages", "gaps", "edges"))
        for key, raw, message in (
                ("gap-stages.csv", b"", "incorrect columns"),
                ("gaps.csv", gaps + b"invalid,short\n", "field count"),
                ("gaps.csv", gaps + gaps.split(b"\n", 1)[1], "differ from source"),
                ("gap-stages.csv", staged.replace(b"provenance", b"unknown"), "invalid gap stage"),
                ("gap-stages.csv", staged.replace(b"provenance", b"buildInputs"), "stage counts"),
                ("edges.csv", edges.replace(b"optionalDependencies-optional", b"dependencies"), "absent optional"),
                ("opinion.md", b"all clear", "opinion differs")):
            with self.subTest(key=key, message=message), self.assertRaisesRegex(ValueError, message):
                validate(replacement(files, key, raw))
        # Rehash both gap tables while keeping every counter unchanged.
        ref = next(r["ref"] for r in rows(files, "adjacency") if r["status"] == "unresolved").encode()
        edited = replacement(files, "gaps.csv", gaps.replace(ref, b"wrong-id"))
        with self.assertRaisesRegex(ValueError, "graph gaps"):
            validate(replacement(edited, "gap-stages.csv", staged.replace(ref, b"wrong-id")))

    def test_summary_fields_are_bound_to_source_rows(self):
        files = inventory(sample_npm())
        for section, field in (("tables", "edges"), ("tables", "gaps"), ("gapStages", "provenance"),
                               ("gaps", "dependency-unresolved"), ("observations", "absentOptionalNpmEdges"),
                               ("dependencyGraph", "missingAdjacencies"), ("dependencyGraph", "unresolvedParents"),
                               ("dependencyGraph", "unresolvedByRelation")):
            summary = strict(files["summary.json"])
            counts = summary["coverage"]
            target = counts["checks"] if section == "dependencyGraph" else counts
            target[section][field] = 0
            with self.subTest(section=section, field=field), self.assertRaises(ValueError):
                validate({**files, "summary.json": encode(summary)})

    def test_optional_only_and_missing_external_versions_cannot_be_declared_empty(self):
        for missing_version in (True, False):
            with self.subTest(missing_version=missing_version):
                tree = self.complete()
                lock = strict(tree.files["package-lock.json"])
                package = lock["packages"]["node_modules/sample"]
                if missing_version:
                    del package["version"]
                else:
                    package["peerDependencies"] = {"absent": "1"}
                    package["peerDependenciesMeta"] = {"absent": {"optional": True}}
                tree.files["package-lock.json"] = encode(lock)
                files = inventory(tree)
                state = "missing-version" if missing_version else "unresolved"
                self.assertEqual(stats(files)["states"], {"observed": 2, state: 1})
                self.assertFalse(stats(files)["complete"])
                partial, = strict(files[DEPENDENCY_EVIDENCE])["incompleteSets"]
                self.assertEqual(partial["status"], state)
                self.assertNotIn("knownTargets", partial)
                if missing_version:
                    row, = [r for r in rows(files, "licenses") if r["ecosystem"] == "npm"]
                    self.assertEqual(row["version"], "")
                    self.assertNotIn("purl", next(c for c in strict(files["sbom.cdx.json"])["components"]
                                                  if c["bom-ref"] == row["ref"]))

    def test_known_empty_and_absent_inputs_are_distinct(self):
        empty = inventory(mock_tree({"package.json": '{"name":"empty"}'}))
        self.assertEqual(stats(empty)["states"]["leaf"], 1)
        for files in ({"package.json": '{"dependencies":{"unlocked":"1"}}'},
                      {"src/Tool.csproj": "<Project/>"},
                      {".config/dotnet-tools.json": '{"tools":{"tool":{"version":"4.0.0"}}}'},
                      {"Dockerfile": "FROM example:1.0\n"},
                      {"blob.zip": b"PK\x03\x04"},
                      {"packages.lock.json": "{}"},
                      {"package-lock.json": "{}"}):
            with self.subTest(paths=list(files)):
                result = inventory(mock_tree(files))
                self.assertFalse(stats(result)["complete"])
                self.assertIn("unverified", stats(result)["states"])
                self.assertNotIn("leaf", stats(result)["states"])
        tools = inventory(mock_tree({".config/dotnet-tools.json": '{"tools":{"tool":{"version":"4.0.0"}}}'}))
        self.assertEqual([r["relation"] for r in rows(tools, "licenses")], ["tool"])
        self.assertFalse(stats(inventory(mock_tree({})))["complete"])

    def test_stale_lock_and_unreachable_components_fail_closed(self):
        for change in ("identity", "extra"):
            with self.subTest(change=change):
                tree = self.complete()
                data = strict(tree.files["package-lock.json"])
                if change == "identity":
                    data["name"] = "wrong-project"
                else:
                    data["packages"]["node_modules/orphan"] = {"version": "2.0.0"}
                tree.files["package-lock.json"] = encode(data)
                result = inventory(tree)
                self.assertFalse(stats(result)["complete"])
                codes = {row["code"] for row in rows(result, "gaps")}
                self.assertIn("npm-manifest-lock-drift" if change == "identity" else "disconnected-component", codes)

    def test_project_and_file_versions_are_bound_to_evidence(self):
        tree = mock_tree({"src/A.csproj": "<Project/>",
                          "src/packages.lock.json": '{"version":2,"dependencies":{"net11.0":{}}}',
                          "font.woff2": b"font payload"})
        files = inventory(tree)
        self.assertTrue(stats(files)["complete"])
        self.assertEqual(stats(files)["states"]["leaf"], 2)
        versions = {r["ecosystem"]: r["version"] for r in rows(files, "licenses")}
        self.assertEqual(versions, {"project": tree.commit, "file": "sha256:" + sha(tree.files["font.woff2"])})
        bom = strict(files["sbom.cdx.json"])
        del bom["components"][0]["version"]
        with self.assertRaisesRegex(ValueError, "version"):
            validate(replacement(files, "sbom.cdx.json", encode(bom)))
        with self.assertRaisesRegex(ValueError, "dependency status"):
            validate(replacement(files, "adjacency.csv", files["adjacency.csv"].replace(b"leaf", b"unverified")))
        forged_assets = files["assets.csv"].replace(sha(tree.files["font.woff2"]).encode(), b"f" * 64)
        with self.assertRaisesRegex(ValueError, "file revision"):
            validate(replacement(files, "assets.csv", forged_assets))

    def test_source_project_without_package_version_and_consumer_specific_link(self):
        tree = mock_tree({"src/App/App.csproj":
                          '<Project><ItemGroup><ProjectReference Include="../Lib/Lib.csproj"/></ItemGroup></Project>',
                          "src/Lib/Lib.csproj": "<Project/>",
                          "src/Lib/packages.lock.json": '{"version":2,"dependencies":{"net11.0":{}}}',
                          "src/App/packages.lock.json":
                          '{"version":2,"dependencies":{"net11.0":{"Lib":{"type":"Project"}}}}'})
        files = inventory(tree)
        self.assertTrue(stats(files)["complete"])
        nested, = [row for row in rows(files, "licenses") if row["ecosystem"] == "local-project"]
        self.assertEqual(nested["version"], tree.commit)
        self.assertEqual(nested["location"], "src/Lib/Lib.csproj")

    def test_embedded_file_keeps_its_observed_container(self):
        files = inventory(mock_tree({"card.svg": '<image href="data:image/png;base64,aW1hZ2UgZGF0YQ=="/>'}))
        ids = {r["relation"]: r["ref"] for r in rows(files, "licenses")}
        self.assertTrue(stats(files)["complete"])
        self.assertEqual(stats(files)["states"]["leaf"], 1)
        edge, = [r for r in rows(files, "edges") if r["relation"] == "embedded-payload"]
        self.assertEqual((edge["parent"], edge["child"]), (ids["tracked"], ids["inline"]))

    def test_docker_build_requests_are_not_resolved_packages(self):
        pin = "d" * 40
        tree = mock_tree({"deploy/Dockerfile": (
            "# RUN go get example.org/ignored@v1.0.0\n"
            "RUN git remote add origin https://github.com/example/test.git && git fetch --depth=1 origin " + pin +
            "\nRUN go mod download example.org/lib@v1.2.3 \\\n"
            "   && go get example.org/lib/tool@v1.2.3 example.org/other@" + pin + " \\\n"
            "   && go mod edit -require=example.org/lib@v1.2.3\n"
            "RUN go install example.org/tool@v2.2.0 && go install example.org/tool@v2.2.0\n"
            "RUN go get example.org/unknown@$VERSION\n")})
        files = inventory(tree)
        requests = rows(files, "licenses")
        self.assertEqual(len(requests), 7)
        self.assertEqual(len({r["location"] for r in requests}), 7)
        self.assertEqual({r["version"] for r in requests}, {"v1.2.3", "v2.2.0", pin})
        self.assertTrue(all(row["relation"] == "requested" and not row["license"] for row in requests))
        self.assertEqual(stats(files)["states"], {"unverified": 8})
        self.assertIn("unparsed-go-request", {r["code"] for r in rows(files, "gaps")})
        self.assertNotIn(b"$VERSION", files["declarations.csv"])

    def test_cli_runtime_version_mismatch_does_not_bind_to_local_package(self):
        runtime = {"runtimeTarget": {"name": "net11.0"}, "targets": {"net11.0": {CLI + "/1.1.0": {}}}}
        files = {"tools/" + CLI + ".deps.json": encode(runtime)}
        with self.assertRaisesRegex(ValueError, "CLI runtime identity"):
            cli_graph(Inventory(mock_tree({})), files, "bundle", "local", "2.0.0", [], None)

    def test_stale_nuget_lock_and_missing_requested_dependency(self):
        project = ('<Project><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>'
                   '<ItemGroup><PackageReference Include="A" Version="2.0.0" /></ItemGroup></Project>')
        graph = {"A": {"type": "Direct", "requested": "[1.0.0, )", "resolved": "1.0.0"}}
        for target, packages, diagnostic in (("net10.0", graph, "nuget-graph-unverified"),
                                             ("net11.0", graph, "nuget-lock-request-drift"),
                                             ("net11.0", {}, "missing-direct-nuget")):
            with self.subTest(diagnostic=diagnostic):
                lock = {"version": 2, "dependencies": {target: packages}}
                files = inventory(mock_tree({"src/App.csproj": project, "src/packages.lock.json": encode(lock)}))
                self.assertFalse(stats(files)["complete"])
                self.assertIn(diagnostic, {r["code"] for r in rows(files, "gaps")})
                if not packages:
                    self.assertEqual(stats(files)["unresolvedRequests"], 1)
                if target == "net10.0":
                    self.assertFalse(any("purl" in item for item in strict(files["sbom.cdx.json"])["components"]))

    def test_incomplete_cli_records_then_replays_with_nonzero_status(self):
        tree = sample_npm()
        with TemporaryDirectory() as tmp, patch("audit.Tree.load", return_value=tree), \
                patch("audit.git", return_value=b"8" * 40), patch("audit.BASE", "8" * 40):
            args = ["audit.py", "--repo", ".", "--commit", tree.commit, "--out", tmp]
            for flags in ([], ["--check"]):
                errors = io.StringIO()
                with patch.object(sys, "argv", args + flags), contextlib.redirect_stderr(errors), \
                        contextlib.redirect_stdout(io.StringIO()), self.assertRaises(SystemExit) as failure:
                    main()
                self.assertEqual(failure.exception.code, 2)
                self.assertIn("Dependency graph incomplete", errors.getvalue())
                self.assertIn("Missing dependency sets total 1", errors.getvalue())
                self.assertIn("0 optional npm peer requests", errors.getvalue())
                self.assertIn("dependency-evidence.json records 2 distinct edges", errors.getvalue())
                self.assertIn("reaches 2 additional components", errors.getvalue())
                self.assertIn("graph finalization for 1", errors.getvalue())
                self.assertTrue((Path(tmp) / tree.commit / "adjacency.csv").is_file())


class RestoreTests(unittest.TestCase):
    def test_relocated_consumer_checks_nested_requests_links_and_versions(self):
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            a, b = "src/App/App.csproj", "src/Lib/Lib.csproj"
            origin = root / "original-build"
            first, second = str(origin / a), str(origin / b)
            tfm = "net11.0"
            top = {"version": "1.0.0", "restore": {"projectPath": first,
                   "frameworks": {tfm: {"projectReferences": {second: {}}}}}, "frameworks": {tfm: {}}}
            nested = {"version": "2.0.0", "restore": {"projectPath": second, "frameworks": {tfm: {}}},
                      "frameworks": {tfm: {"dependencies": {"Library": {"target": "Package",
                                                                         "version": "[3.0.0, )"}}}}}
            data = {"project": top, "targets": {tfm: {
                        "Lib/2.0.0": {"type": "project", "dependencies": {"Library": "3.0.0"}},
                        "Library/3.0.0": {"type": "package"}}},
                    "libraries": {"Lib/2.0.0": {"type": "project", "msbuildProject": "../Lib/Lib.csproj"},
                                  "Library/3.0.0": {"type": "package"}}}
            obj = root / "src/App/obj"
            obj.mkdir(parents=True)
            (obj / "project.assets.json").write_bytes(encode(data))

            artifacts = []

            def restore(lib, version="2.0.0"):
                spec = {"projects": {first: top, second: lib}}
                (obj / "App.csproj.nuget.dgspec.json").write_bytes(encode(spec))
                return load_restore(root, a, {a: {}, b: {"Library": "3.0.0"}}, {a: {b}, b: set()},
                                    {a: {}, b: {}}, {a: ("1.0.0", {tfm}), b: (version, {tfm})}, artifacts)[1]

            self.assertEqual(restore(nested), "matched-relocated-spec")
            self.assertEqual(artifacts, [(a, sha(encode(data)), sha((obj / "App.csproj.nuget.dgspec.json").read_bytes()))])
            self.assertEqual(restore(nested, "2.1.0"), "project-version-mismatch")
            self.assertEqual(restore(dict(nested, version="2.1.0"), "2.1.0"), "linked-version-mismatch")
            self.assertEqual(restore(dict(nested, frameworks={tfm: {}})), "direct-reference-mismatch")
            nested["frameworks"][tfm]["dependencies"]["Library"]["version"] = "[4.0.0, )"
            self.assertEqual(restore(nested), "requested-version-mismatch")

    def test_case_insensitive_direct_package_and_duplicate_resolution(self):
        project = "src/App.csproj"
        tfm = "net11.0"
        with TemporaryDirectory() as tmp:
            assets = {"project": {"restore": {"projectPath": str(Path(tmp) / project), "frameworks": {tfm: {}}},
                                  "frameworks": {tfm: {"dependencies": {"A": {"version": "1.0.0"}}}}},
                      "targets": {tfm: {"a/1.0.0": {"type": "package"}}},
                      "libraries": {"a/1.0.0": {"type": "package"}}}
            self.assertTrue(nuget_graph(assets, project)[tfm]["a"]["direct"])
            for scope in (assets["targets"][tfm], assets["libraries"]):
                scope["a/2.0.0"] = {"type": "package"}
            with self.assertRaisesRegex(ValueError, "ambiguous NuGet target"):
                nuget_graph(assets, project)


if __name__ == "__main__":
    unittest.main()
