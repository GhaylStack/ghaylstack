using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace SourceAudit;

internal sealed record BindingScope(string? Project, string Mode, string? Target,
    int PackageReferences, string[] ProjectClosure, int ConditionalEdges, int UnresolvedEdges,
    string[] Files, string? MetadataProject, string[] Imports,
    SortedDictionary<string, int> CompilerErrors, SourceLinks Links);

/// <summary>
/// Approximate managed project boundaries without invoking MSBuild. Resolve only
/// explicit project edges. Dependencies are Roslyn compilations, never loaded DLLs.
/// </summary>
internal static class ProjectScope
{
    private static readonly StringComparer Ordinal = StringComparer.Ordinal;

    private static readonly Regex QualifiedName = new(@"^[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex SimpleAssembly = new(@"^[a-zA-Z0-9_][a-zA-Z0-9_.-]*\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    // Only read literal names. Dynamic values cannot supply code or filenames.
    private static (string Name, SyntaxTree Support) EnvironmentFor(Input? file, int index, string[] imports)
    {
        var declarations = new List<string>();
        foreach (string ns in imports)
        {
            if (!QualifiedName.IsMatch(ns)) throw new InvalidDataException("Invalid import.");
            declarations.Add($"global using {ns};");
        }
        string name = "StaticEvidence_" + index;
        if (file != null)
        {
            using var reader = XmlReader.Create(new MemoryStream(file.Bytes),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var elements = XDocument.Load(reader).Descendants()
                .Where(x => x.Attribute("Condition") == null && x.Parent?.Attribute("Condition") == null).ToArray();
            string projectName = elements.LastOrDefault(x => x.Name.LocalName == "AssemblyName")?.Value.Trim()
                ?? Path.GetFileNameWithoutExtension(file.Path);
            if (SimpleAssembly.IsMatch(projectName)) name = projectName;
            foreach (var element in elements.Where(x => x.Name.LocalName == "InternalsVisibleTo"))
            {
                string? friend = (string?)element.Attribute("Include");
                if (friend != null && SimpleAssembly.IsMatch(friend))
                    declarations.Add($"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{friend}\")]");
            }
        }
        return (name, CSharpSyntaxTree.ParseText(string.Join("\n", declarations), new CSharpParseOptions(LanguageVersion.Latest)));
    }

    internal static IEnumerable<Features> Analyze(GitSnapshot snapshot, Project[] graph,
        BindingCatalog catalog, bool reference, Action<BindingScope> log)
    {
        if (!reference) catalog.Validate(snapshot, graph);
        var projects = graph.Where(x => x.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(x => x.Path, Ordinal);
        var owners = projects.Keys.GroupBy(Parent, Ordinal)
            .ToDictionary(g => g.Key, g => g.Count() == 1 ? g.Single() : "", Ordinal);
        var sources = snapshot.Files.Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(x => x.Path, Ordinal);
        var links = projects.ToDictionary(x => x.Key, x => x.Value.InvalidXml ? new SourceLinks([], [])
            : SourceLinks.Read(snapshot.Files.Single(f => f.Path == x.Key), sources), Ordinal);
        links.Add("", new SourceLinks([], []));
        var consumers = links.SelectMany(p => p.Value.Paths.Select(file => (File: file, Project: p.Key)))
            .ToLookup(x => x.File, x => x.Project, Ordinal);
        string Primary(string path)
        {
            string owner = Owner(path, owners);
            if (owner != "" || consumers[path].Count() != 1) return owner;
            return consumers[path].Single();
        }
        var folders = sources.Values.ToLookup(f => Primary(f.Path), Ordinal);
        var completed = new Dictionary<string, (CSharpCompilation Compilation, string[] Closure)>(Ordinal);
        var pending = new HashSet<string>(Ordinal);

        void Compile(string path)
        {
            if (completed.ContainsKey(path)) return;
            if (!pending.Add(path))
                throw new InvalidDataException("Circular project reference at " + path);
            var edges = projects.TryGetValue(path, out var project)
                ? project.Edges.Where(edge => edge.Kind == "ProjectReference").ToArray() : [];
            var dependencies = new SortedSet<string>(Ordinal);
            int unresolved = 0;
            foreach (var edge in edges)
            {
                if (edge.ResolvedProject is not { } child || !projects.ContainsKey(child))
                {
                    unresolved++;
                    continue;
                }
                Compile(child);
                dependencies.Add(child);
                dependencies.UnionWith(completed[child].Closure);
            }

            var files = folders[path].ToArray();
            string metadata = catalog.MetadataSource(path, reference);
            catalog.Inventory.Projects.TryGetValue(metadata, out var details);
            string[] imports = details?.GlobalNamespaces ?? [];
            var (name, support) = EnvironmentFor(project == null || project.InvalidXml ? null :
                snapshot.Files.Single(x => x.Path == path), completed.Count, imports);
            var references = catalog.References(metadata)
                .Concat(dependencies.Select(x => completed[x].Compilation.ToMetadataReference()));
            var inputs = files.Concat(links[path].Paths.Select(x => sources[x])).DistinctBy(x => x.Path, Ordinal);
            var compilation = CSharpCompilation.Create(name,
                inputs.Select(Extract.Parse).Append(support).Concat(imports.Length == 0 ? [Extract.Implicit] : []), references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, concurrentBuild: false));
            string[] closure = [.. dependencies];
            completed.Add(path, (compilation, closure));
            pending.Remove(path);

            string mode = path.Length == 0 ? "unassigned"
                : details is null ? "platform-only"
                : reference ? "candidate-package-proxy" : "candidate-restored";
            var errors = new SortedDictionary<string, int>(Ordinal);
            foreach (var issue in compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
                errors[issue.Id] = errors.GetValueOrDefault(issue.Id) + 1;
            log(new BindingScope(path.Length == 0 ? null : path, mode, details?.Framework,
                details?.References.Length ?? 0, closure, edges.Count(e => e.Condition != null),
                unresolved, files.Select(x => x.Path).ToArray(), details == null ? null : metadata, imports, errors,
                links[path]));
        }

        foreach (string name in projects.Keys.Order(Ordinal)) Compile(name);
        if (folders.Contains("")) Compile("");
        // Retain Git traversal order for the comparison index and tie-breaking.
        var models = completed.ToDictionary(p => p.Key,
            p => p.Value.Compilation.SyntaxTrees.Where(x => x.FilePath.Length != 0)
                .ToDictionary(x => x.FilePath, Ordinal), Ordinal);
        foreach (var file in snapshot.Files.Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            string path = Primary(file.Path);
            var tree = models[path][file.Path];
            var model = completed[path].Compilation.GetSemanticModel(tree, ignoreAccessibility: true);
            yield return Extract.Analyze(snapshot.Commit, file, model);
        }
    }

    private static string Parent(string path)
    {
        int pivot = path.LastIndexOf('/');
        return pivot < 0 ? "" : path[..pivot];
    }

    private static string Owner(string path, Dictionary<string, string> owners)
    {
        string folder = Parent(path);
        while (true)
        {
            if (owners.TryGetValue(folder, out string? project)) return project;
            if (folder.Length == 0) return "";
            folder = Parent(folder);
        }
    }
}
