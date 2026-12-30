using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.CodeAnalysis;

namespace SourceAudit;

internal sealed record AssemblyAsset(string Sha256, string Package, string PackageArchiveHash);
internal sealed record Restored(string SourceSha256, string Framework, string[] References,
    string[]? GlobalNamespaces = null);
internal sealed record Inventory(string Revision, Dictionary<string, Restored> Projects,
    string[] MissingProjects, Dictionary<string, AssemblyAsset> Assemblies,
    Dictionary<string, string>? ReferenceProxies = null);

/// <summary>Only the auditor's trusted, offline package cache supplies PE metadata.</summary>
internal sealed class BindingCatalog
{
    private readonly Dictionary<string, PortableExecutableReference> _images = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ManagedFile> _identities = new(StringComparer.Ordinal);
    internal ReferencePlatform? Platform { get; private set; }
    internal Inventory Inventory { get; }
    internal string CatalogHash { get; }

    internal BindingCatalog(Inventory inventory, string hash)
    {
        Inventory = inventory;
        CatalogHash = hash;
    }

    internal static BindingCatalog Open(string jsonFile, string packageRoot, string? packs = null)
    {
        var bytes = File.ReadAllBytes(jsonFile);
        var inventory = JsonSerializer.Deserialize<Inventory>(bytes, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            AllowDuplicateProperties = false,
            PropertyNameCaseInsensitive = false,
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
        }) ?? throw new InvalidDataException("Missing reference inventory.");
        if (inventory.Projects.Count == 0 || inventory.Assemblies.Count == 0 ||
            inventory.MissingProjects.Length != inventory.MissingProjects.Distinct(StringComparer.Ordinal).Count() ||
            inventory.Projects.Values.Any(p => p.References.Length != p.References.Distinct(StringComparer.Ordinal).Count()))
            throw new InvalidDataException("Empty or duplicate reference inventory.");
        if (inventory.ReferenceProxies?.Any(p => !p.Key.EndsWith(".csproj", StringComparison.Ordinal)
            || inventory.Projects.ContainsKey(p.Key) || !inventory.Projects.ContainsKey(p.Value)) == true)
            throw new InvalidDataException("Invalid project proxy mapping.");
        var catalog = new BindingCatalog(inventory, Hash(bytes));
        if (packs != null) catalog.Platform = ReferencePlatform.Read(packs);
        string root = Path.GetFullPath(packageRoot);
        var used = inventory.Projects.Values.SelectMany(x => x.References).ToHashSet(StringComparer.Ordinal);
        if (!used.SetEquals(inventory.Assemblies.Keys))
            throw new InvalidDataException("Incomplete reference inventory.");

        foreach (var (path, item) in inventory.Assemblies)
        {
            string absolute = LocalFile(root, path);
            byte[] contents = File.ReadAllBytes(absolute);
            if (Hash(contents) != item.Sha256 || string.IsNullOrWhiteSpace(item.Package) ||
                !path.StartsWith(item.Package + "/", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(item.PackageArchiveHash))
                throw new InvalidDataException("Assembly fingerprint mismatch for " + path);
            // Roslyn receives these exact bytes. No assembly loading, project evaluation or generators.
            catalog._images.Add(path, MetadataReference.CreateFromImage(contents, filePath: path));
            if (catalog.Platform != null) catalog._identities.Add(path, ReferencePlatform.Describe(contents, false));
        }
        return catalog;
    }

    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    internal string MetadataSource(string project, bool reference)
    {
        if (!reference || Inventory.ReferenceProxies is null ||
            !Inventory.ReferenceProxies.TryGetValue(project, out string? mapped)) return project;
        if (Inventory.Projects.ContainsKey(project) || !Inventory.Projects.ContainsKey(mapped))
            throw new InvalidDataException("Invalid project proxy mapping.");
        return mapped;
    }

    internal static string LocalFile(string root, string relative) => LocalPath(root, relative, false);

    internal static string LocalPath(string root, string relative, bool directory)
    {
        string[] parts = relative.Split('/');
        if ((!directory && !relative.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) ||
            parts.Length < 3 || parts.Any(p => p is "" or "." or ".." ||
                p.Contains(':') || p.Contains('\\') || p.TrimEnd(' ', '.') != p ||
                p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new InvalidDataException("Invalid local metadata path.");
        string location = Path.GetFullPath(root);
        if ((File.GetAttributes(location) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory)
            throw new InvalidDataException("Expected a local metadata directory.");
        for (int index = 0; index < parts.Length; index++)
        {
            location = Path.Join(location, parts[index]);
            var attributes = File.GetAttributes(location);
            if ((attributes & FileAttributes.ReparsePoint) != 0 ||
                ((attributes & FileAttributes.Directory) != 0) != (directory || index < parts.Length - 1))
                throw new InvalidDataException("Unexpected or linked assembly path.");
        }
        return location;
    }

    internal void Validate(GitSnapshot candidate, Project[] graph)
    {
        if (candidate.Commit != Inventory.Revision)
            throw new InvalidDataException("The reference inventory is for another revision.");
        var byPath = graph.Where(x => x.Path.StartsWith("src/", StringComparison.Ordinal)
            && x.Path.EndsWith(".csproj", StringComparison.Ordinal)).ToDictionary(x => x.Path);
        if (Inventory.MissingProjects.Intersect(Inventory.Projects.Keys).Any() ||
            !byPath.Keys.ToHashSet().SetEquals(Inventory.Projects.Keys.Concat(Inventory.MissingProjects)))
            throw new InvalidDataException("Unexpected project inventory.");
        foreach (var (path, project) in Inventory.Projects)
        {
            if (byPath[path].Sha256 != project.SourceSha256 || byPath[path].InvalidXml)
                throw new InvalidDataException("Unexpected project declaration for " + path);
        }
    }

    internal static bool FirstCopy(Dictionary<string, string> fingerprints, string path, string digest)
    {
        string name = Path.GetFileName(path);
        if (fingerprints.TryAdd(name, digest)) return true;
        if (fingerprints[name] != digest)
            throw new InvalidDataException("Conflicting assembly bytes for " + name);
        return false;
    }

    internal IEnumerable<MetadataReference> References(string project)
    {
        if (!Inventory.Projects.TryGetValue(project, out var details))
            return Platform?.Resolve([]) ?? Extract.References;
        var unique = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var resolved = new List<MetadataReference>();
        var images = new List<(ManagedFile, MetadataReference)>();
        foreach (string path in details.References)
        {
            if (!FirstCopy(unique, path, Inventory.Assemblies[path].Sha256)) continue;
            if (Platform == null) resolved.Add(_images[path]);
            else images.Add((_identities[path], _images[path]));
        }
        if (Platform != null) return Platform.Resolve(images);
        resolved.AddRange(Extract.References.Where(x => !unique.ContainsKey(Path.GetFileName(x.Display)!)));
        return resolved;
    }
}
