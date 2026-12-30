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
    }
}
