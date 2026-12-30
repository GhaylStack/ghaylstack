using System.Text;

namespace SourceAudit;

internal static class Calibration
{
    private const string Sample = """
        namespace Example;
        public static class Totals
        {
            public static int Accumulate(int[] values)
            {
                int total = 0;
                foreach (int value in values)
                {
                    if (value > 42) total += Math.Abs(value);
                    else total -= Math.Max(1, value);
                }
                return Math.Clamp(total, 0, 100);
            }
        }
        """;

    private static Input Source(string path, string code) => new(path, "synthetic", Encoding.UTF8.GetBytes(code));

    private static Features Read(string code)
        => Extract.Analyze(new GitSnapshot("calibration", [Source("Moved.cs", code)], [])).Single();

    private static void Check(bool result, string label)
    {
        if (!result) throw new InvalidOperationException("Calibration failed: " + label);
        Console.WriteLine("PASS " + label);
    }

    public static void Run()
    {
        var index = new Comparison();
        var original = Read(Sample);
        Check(original.File is { ParseErrors: 0, InvalidOperations: 0, BoundApis: >= 3 }, "bind framework APIs");
        index.Add(original);
        index.Add(original);
        Check(index.DistinctReferences == 1, "deduplicate equivalent reference records");
        Check(index.Find(Read(Sample)).Signal == "BYTES", "byte identity");
        Check(index.Find(Read("/* unrelated */\n" + Sample)).Signal == "TOKENS", "trivia-only edits");
        string renamed = Sample.Replace("total", "score").Replace("values", "numbers").Replace("value", "item");
        var alpha = index.Find(Read(renamed));
        Check(alpha.Signal == "ALPHA" && alpha.Best?.OperationDice == 1, "renames preserve binding and identifier relationships");
        Check(index.Find(Read(Sample.Replace("42", "41"))).Signal == "TREE", "changed literal is structural similarity only");
        var altered = index.Find(Read(Sample.Replace("Math.Max", "Math.Min")));
        Check(altered.Best?.OperationDice < 1, "different API detected despite identical syntax shape");
        Check(index.Find(Read(Sample.Replace("return Math.Clamp", "total++; return Math.Clamp"))).Signal == "NEAR",
            "inserted statement");
        int start = renamed.IndexOf('{', renamed.IndexOf("Accumulate", StringComparison.Ordinal));
        var cut = index.Find(Read("class Other { static int M(int[] x) " +
            renamed[start..].Replace("numbers", "x")));
        Check(cut.Clones.Count == 1, "copied method detected in a different declaration");
        Check(cut.Clones.Single() is { DistinctOrigins: 1, SemanticVariants: 1, RevisionPaths: 1, MatchedOccurrences: 1 },
            "a repeated ingestion is counted once");
        var replay = new Comparison();
        var witness = original.File;
        replay.Add(original);
        replay.Add(original with { File = witness with { Commit = "another", Operations = "bound-differently" } });
        replay.Add(original with { File = witness with { Path = "Elsewhere.cs" } });
        Check(replay.Find(original).Clones.Single() is
            { DistinctOrigins: 1, MatchedOccurrences: 3, SemanticVariants: 2, RevisionPaths: 3 },
            "identical blob and line do not gain origins when compilation or revision changes");
        var repeated = new Comparison();
        var body = witness.Bodies.Single();
        repeated.Add(original with { File = witness with { Bodies = [body, body with { FirstLine = body.FirstLine + 20 }] } });
        Check(repeated.Find(original).Clones.Single() is
            { DistinctOrigins: 2, MatchedOccurrences: 2, SemanticVariants: 1, RevisionPaths: 1 },
            "two positions in one blob remain separate");
        var small = index.Find(Read("class Empty { }"));
        Check(small is { Signal: "UNVERIFIED", Clones.Count: 0 }, "unrelated small type stays unverified");
        Check(Read("class Broken { void M( }").File.ParseErrors > 0, "record parser errors");
        Check(Read("#if NEVER\nclass P { }\n#endif").File.DisabledRegions > 0, "flag skipped conditional code");
        var projects = DirectGraph.Read(new GitSnapshot("test", [
            Source("lib/A.csproj", """<Project><ItemGroup><ProjectReference Include="..\B.csproj"/></ItemGroup></Project>"""),
            Source("B.csproj", "<Project/>"),
            Source("Untrusted.props", "<!DOCTYPE x><Project/>")
        ], [])).ToArray();
        Check(projects[0].Edges.Single().ResolvedProject == "B.csproj", "relative dependency resolution");
        Check(projects[2].InvalidXml, "prohibit DTD expansion");
        CheckProjects();
    }

    private static void CheckProjects()
    {
        Input ProjectAt(string folder, string? dependency = null) =>
            Source($"src/{folder}/{folder}.csproj", dependency is null ? "<Project/>" :
                $"<Project><ItemGroup><ProjectReference Include=\"../{dependency}/{dependency}.csproj\"/></ItemGroup></Project>");
        var snapshot = new GitSnapshot("pinned", [
            ProjectAt("Client", "Logic"), ProjectAt("Logic", "Shared"), ProjectAt("Shared"), ProjectAt("Detached"),
            Source("src/Client/Nested/Use.cs", "class Use { int F() => Api.Parse(8) + Logic.Min(); }"),
            Source("src/Shared/Api.cs", "public static class Api { public static int Parse(int num) => num; }"),
            Source("src/Logic/Logic.cs", "public static class Logic { public static int Min() => Api.Parse(0); }"),
            Source("src/Detached/Api.cs", "public static class Api { public static string Parse() => \"\"; }"),
            Source("outside.cs", "class Outside {}")
        ], []);
        var graph = DirectGraph.Read(snapshot).ToArray();
        var inventory = new Inventory(snapshot.Commit, graph.ToDictionary(p => p.Path,
            p => new Restored(p.Sha256, "net11.0", [])), [], []);
        var catalog = new BindingCatalog(inventory, "synthetic");
        var scopes = new List<BindingScope>();
        var results = ProjectScope.Analyze(snapshot, graph, catalog, false, scopes.Add).ToArray();
        var use = results.Single(x => x.File.Path.EndsWith("Use.cs", StringComparison.Ordinal));
        Check(use.File is { InvalidOperations: 0, BoundApis: 2 }, "isolate duplicate names and bind transitive project APIs");
        Check(scopes.Single(x => x.Files.Contains(use.File.Path)).ProjectClosure.Length == 2,
            "record explicit transitive resolution");
        Check(scopes.Single(x => x.Mode == "unassigned").Files.SequenceEqual(["outside.cs"]),
            "account for ownerless source");
        var linked = new GitSnapshot("test", [
            Source("src/Linked/Lib.csproj", """
                <Project><ItemGroup>
                  <Compile Include="../../shared/**/*.cs" Exclude="../../shared/Disabled.cs;../../shared/bin/**"/>
                  <Compile Include="../Shared/Other.cs" />
                  <Compile Include="../../../invalid.cs" />
                </ItemGroup></Project>
                """),
            Source("src/Linked/Consumer.cs", "class Example { int M() => Common.Value() + Other.Number(); }"),
            Source("shared/Helpers/Common.cs", "class Common { public static int Value() => 1; }"),
            Source("shared/Disabled.cs", "class Common { }"),
            Source("shared/bin/Incidental.cs", "class Common { }"),
            Source("src/Shared/Other.cs", "class Other { public static int Number() => 3; }"),
            ProjectAt("Shared")
        ], []);
        var linkScopes = new List<BindingScope>();
        var linkedRows = ProjectScope.Analyze(linked, DirectGraph.Read(linked).ToArray(), catalog,
            true, linkScopes.Add).ToArray();
        var target = linkScopes.Single(x => x.Project == "src/Linked/Lib.csproj");
        Check(target.Files.Length == 2 && target.Links.Paths.Length == 2 &&
            target.Links.Unresolved.SequenceEqual(["../../../invalid.cs"]), "match literal links, exclude files and reject traversal");
        Check(linkedRows.Length == 5 && linkedRows[0].File is { InvalidOperations: 0, BoundApis: 2 },
            "bind shared source without duplicate inventory");
        Check(results.Select(x => x.File.Path).SequenceEqual(Extract.Analyze(snapshot).Select(x => x.File.Path)),
            "one row per file in original order");
        scopes.Clear();
        _ = ProjectScope.Analyze(snapshot with { Commit = "upstream" }, graph, catalog, true, scopes.Add).ToList();
        Check(scopes.Count(x => x.Mode == "candidate-package-proxy") == 4,
            "label reference approximations");
        var aliases = new Dictionary<string, string> { ["legacy.csproj"] = "src/Client/Client.csproj" };
        var mapped = new BindingCatalog(inventory with { ReferenceProxies = aliases }, "test");
        Check(mapped.MetadataSource("legacy.csproj", true) == "src/Client/Client.csproj" &&
            mapped.MetadataSource("legacy.csproj", false) == "legacy.csproj", "limit aliases to reference metadata");
        aliases["legacy.csproj"] = "absent.csproj";
        Reject(() => mapped.MetadataSource("legacy.csproj", true), "reject unavailable reference proxy");
        Reject(() => catalog.Validate(snapshot with { Commit = "other" }, graph), "reject stale revision");
        var extra = DirectGraph.Read(new GitSnapshot(snapshot.Commit, [
            Source("tools/Checks.CSPROJ", "<Project/>"), Source("Root.csproj", "<Project/>")
        ], [])).ToArray();
        Check(extra.Length == 2, "discover projects independently of checkout layout");
        var expanded = graph.Concat(extra).ToArray();
        Reject(() => catalog.Validate(snapshot, expanded), "reject partial project coverage");
        var absent = inventory with { MissingProjects = [.. extra.Select(p => p.Path)] };
        new BindingCatalog(absent, "synthetic").Validate(snapshot, expanded);
        var same = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Check(BindingCatalog.FirstCopy(same, "a/Lib.dll", "one") &&
            !BindingCatalog.FirstCopy(same, "b/lib.dll", "one"), "deduplicate identical assembly bytes");
        Reject(() => BindingCatalog.FirstCopy(same, "c/Lib.dll", "other"), "reject conflicting assembly names");
        var platform = new ManagedFile("Core", new Version(11, 0), "sample", true);
        var package = platform with { Shared = false, Version = new Version(8, 0) };
        Check(!ReferencePlatform.PreferPackage(platform, package) &&
            !ReferencePlatform.PreferPackage(platform, package with { Version = platform.Version }) &&
            ReferencePlatform.PreferPackage(platform, package with { Version = new Version(11, 1) }),
            "choose reference pack unless restored metadata is newer");
        Reject(() => ReferencePlatform.PreferPackage(platform, package with { Name = "Other" }),
            "reject incompatible framework resolution");
        Reject(() => catalog.Validate(snapshot, [graph[0] with { Sha256 = "other" }, .. graph[1..]]),
            "reject changed project");
        var cycle = new GitSnapshot("test", [ProjectAt("X", "Y"), ProjectAt("Y", "X")], []);
        Reject(() => ProjectScope.Analyze(cycle, DirectGraph.Read(cycle).ToArray(), catalog, true, _ => { }).ToList(),
            "reject dependency cycles");
        foreach (string name in new[] { "/a/b.dll", "a/../b.dll", "x/y\\z/b.dll", "C:/a/b.dll", "x/y/non-managed.exe" })
            Reject(() => BindingCatalog.LocalFile(".", name), "reject unsafe or unsupported reference " + name);
    }

    private static void Reject(Action attempt, string label)
    {
        try { attempt(); }
        catch (InvalidDataException)
        {
            Check(true, label);
            return;
        }
        throw new InvalidOperationException("Expected rejection: " + label);
    }
}
