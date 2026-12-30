using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp;
using SourceAudit;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args is ["self-test"])
{
    Calibration.Run();
    return 0;
}

BindingCatalog? catalog = null;
if (args is ["bind-refs", var inventory, var packages, var packs, ..] && args.Length == 9)
{
    catalog = BindingCatalog.Open(inventory, packages, packs);
    args = ["scan", .. args[4..]];
}
if (args is ["bind", var manifest, var cache, ..] && args.Length == 8)
{
    catalog = BindingCatalog.Open(manifest, cache);
    args = ["scan", .. args[3..]];
}
if (args.Length < 6 || args.Length % 2 != 0 || args[0] != "scan")
{
    Console.Error.WriteLine("Usage: SourceAudit self-test | scan OUTPUT UPSTREAM REF[,REF...] REPO COMMIT [REPO COMMIT...]");
    Console.Error.WriteLine("       SourceAudit bind CATALOG NUGET_PACKAGES OUTPUT UPSTREAM REF[,REF...] REPO COMMIT");
    Console.Error.WriteLine("       SourceAudit bind-refs CATALOG NUGET_PACKAGES PACKS OUTPUT UPSTREAM REF[,REF...] REPO COMMIT");
    return 2;
}

string output = Path.GetFullPath(args[1]);
if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
    throw new IOException("Choose a new output directory for each independent evidence set.");
Directory.CreateDirectory(output);

var comparison = new Comparison();
var summaries = new List<object>();
var seen = new HashSet<string>();
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
if (catalog is not null)
{
    File.WriteAllText(Path.Combine(output, "binding.json"), JsonSerializer.Serialize(new
    {
        schema = 1, catalog.CatalogHash, catalog.Inventory.Revision,
        restoredProjects = catalog.Inventory.Projects.Count,
        catalog.Inventory.MissingProjects,
        assemblies = catalog.Inventory.Assemblies.Count,
        platformReferences = catalog.Platform?.Digests,
        limitations = "Project folders and declared edges approximate compilation. Conditions, imported build rules, " +
            "unsupported link expressions and generated implementations are not evaluated. Imports may come from local build " +
            "namespace lists. References reuse explicitly attributed candidate metadata proxies. " +
            "Results are investigative signals only."
    }, json));
}
foreach (string reference in args[3].Split(','))
    Analyze("reference", GitSnapshot.Read(args[2], reference));

for (int i = 4; i < args.Length; i += 2)
    Analyze("candidate", GitSnapshot.Read(args[i], args[i + 1]));

var summary = new
{
    schema = 2,
    runtime = RuntimeInformation.FrameworkDescription,
    compiler = typeof(CSharpCompilation).Assembly.GetName().Version?.ToString(),
    uniqueReferenceSignatures = comparison.DistinctReferences,
    snapshots = summaries,
};
File.WriteAllText(Path.Combine(output, "summary.json"),
    JsonSerializer.Serialize(summary, new JsonSerializerOptions(json) { WriteIndented = true }));
return 0;

void Analyze(string kind, GitSnapshot snapshot)
{
    bool reference = kind == "reference";
    string prefix = $"{kind}-{snapshot.Commit}";
    if (!seen.Add(prefix)) return;
    Console.WriteLine(prefix);
    var graph = DirectGraph.Read(snapshot).ToArray();
    File.WriteAllLines(Path.Combine(output, prefix + ".graph.jsonl"),
        graph.Select(item => JsonSerializer.Serialize(item, json)));
    var signals = new SortedDictionary<string, int>(StringComparer.Ordinal);
    int files = 0, malformed = 0, disabled = 0, bound = 0, invalid = 0, bodies = 0, clones = 0;
    using var stream = File.CreateText(Path.Combine(output, prefix + ".cs.jsonl"));
    using var scopes = catalog is null ? null : File.CreateText(Path.Combine(output, prefix + ".scopes.jsonl"));
    var analysis = catalog is null ? Extract.Analyze(snapshot)
        : ProjectScope.Analyze(snapshot, graph, catalog, reference,
            scope => scopes!.WriteLine(JsonSerializer.Serialize(scope, json)));
    foreach (var features in analysis)
    {
        files++;
        var file = features.File;
        if (file.ParseErrors > 0) malformed++;
        if (file.DisabledRegions > 0) disabled++;
        bound += file.BoundApis;
        invalid += file.InvalidOperations;
        bodies += file.Bodies.Count;
        if (reference)
        {
            comparison.Add(features);
            stream.WriteLine(JsonSerializer.Serialize(file, json));
        }
        else
        {
            var result = comparison.Find(features);
            signals[result.Signal] = signals.GetValueOrDefault(result.Signal) + 1;
            clones += result.Clones.Count;
            stream.WriteLine(JsonSerializer.Serialize(result, json));
        }
    }
    if (reference && files == 0)
        throw new InvalidDataException("Reference has no tracked C# source.");

    var counts = new
    {
        kind, snapshot.Commit, files, signals, malformed, disabled,
        boundApiOccurrences = bound, invalidOperations = invalid, bodies, clones,
        projects = graph.Count(g => g.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)),
        invalidXml = graph.Count(g => g.InvalidXml),
        unresolvedProjectEdges = graph.Sum(g => g.Edges.Count(e => e.Kind == "ProjectReference" && e.ResolvedProject == null)),
        snapshot.Unsupported
    };
    Console.WriteLine(JsonSerializer.Serialize(counts, json));
    summaries.Add(counts);
}
