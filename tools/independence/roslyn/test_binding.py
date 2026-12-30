"""Reconciliation controls independent of the project graph builder."""
import unittest

from verify_binding import assignment, check_coverage, closure_for, match_metadata


class ProjectEvidenceTests(unittest.TestCase):
    def test_auxiliary_projects_must_be_declared_exactly_once(self):
        src, tool, kit = "src/Lib.csproj", "tools/Reader.CSPROJ", "templates/Kit.csproj"
        projects = {path: {"sha256": path} for path in (src, tool, kit)}
        restored = {path: {"sourceSha256": path} for path in (src, tool)}
        check_coverage(projects, dict(projects=restored, missingProjects=[kit]))
        for missing in ([], [kit, kit], [tool, kit], [kit, "New.csproj"]):
            with self.subTest(missing=missing), self.assertRaisesRegex(ValueError, "coverage"):
                check_coverage(projects, dict(projects=restored, missingProjects=missing))
        with self.assertRaisesRegex(ValueError, "coverage"):
            check_coverage(projects, dict(projects={src: restored[src]}, missingProjects=[]))
        restored[tool] = restored[src]
        with self.assertRaisesRegex(ValueError, "Catalog project"):
            check_coverage(projects, dict(projects=restored, missingProjects=[kit]))

    def test_diamond_deduplicates_only_resolved_project_edges(self):
        def project(*values):
            return {"edges": [dict(kind="ProjectReference", resolvedProject=v) for v in values]}

        graph = dict(api=project("a", "b", None), a=project("lib"), b=project("lib"), lib=project())
        graph["lib"]["edges"].append(dict(kind="PackageReference", resolvedProject="api"))
        self.assertEqual({"api": ["a", "b", "lib"], "a": ["lib"], "b": ["lib"], "lib": []},
                         closure_for(graph))
        graph["lib"] = project("api")
        with self.assertRaisesRegex(ValueError, "Cyclic"):
            closure_for(graph)

    def test_nearest_owner_precedes_shared_reference(self):
        a, b = "src/A.csproj", "src/part/B.csproj"
        direct, linked, other = "src/part/Value.cs", "other/Shared.cs", "shared/Unused.cs"
        owners = assignment({direct, linked, other}, [a, b], {a: [direct, linked], b: []})
        self.assertEqual({direct: b, linked: a, other: None}, owners)
        self.assertEqual({linked: None}, assignment({linked}, [a, b], {a: [linked], b: [linked]}))

    def test_links_must_be_unique_tracked_sources(self):
        for links in (["unknown.cs"], ["X.cs", "X.cs"]):
            with self.subTest(links=links), self.assertRaisesRegex(ValueError, "source link"):
                assignment({"X.cs"}, [], {"a": links})

    def test_ambiguous_directory_cannot_pick_a_neighbor(self):
        self.assertEqual({"src/P.cs": None}, assignment({"src/P.cs"}, ["src/A.csproj", "src/B.csproj"], {}))

    def test_no_proxy_for_candidate(self):
        a, b = "current.csproj", "previous.csproj"
        catalog = dict(referenceProxies={b: a},
                       projects={a: dict(references=["lib"], framework="net11.0", globalNamespaces=["System"])})
        scope = dict(project=b, metadataProject=a, target="net11.0", imports=["System"],
                     mode="candidate-package-proxy", packageReferences=1)
        match_metadata(scope, catalog, candidate=False)
        with self.assertRaisesRegex(ValueError, "attribution"):
            match_metadata(scope, catalog, candidate=True)
        for key, wrong in (("target", "net10.0"), ("imports", []), ("packageReferences", 4)):
            with self.subTest(key=key), self.assertRaisesRegex(ValueError, "catalog"):
                match_metadata(dict(scope, **{key: wrong}), catalog, candidate=False)

    def test_platform_only_and_unassigned_are_distinct(self):
        bare = dict(project="Main.csproj", mode="platform-only", metadataProject=None, imports=[],
                    target=None, packageReferences=0)
        match_metadata(bare, dict(projects={}), candidate=True)
        with self.assertRaisesRegex(ValueError, "attribution"):
            match_metadata(dict(bare, project=None), dict(projects={}), candidate=True)


if __name__ == "__main__":
    unittest.main()
