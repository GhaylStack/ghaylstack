using System.Reflection.PortableExecutable;
using System.Reflection.Metadata;
using Microsoft.CodeAnalysis;

namespace SourceAudit;

internal sealed record ManagedFile(string Name, Version Version, string Fingerprint, bool Shared);

/// <summary>
/// Pins reference assemblies for the current .NET SDK line. No platform lookup
/// or MSBuild invocation is performed on behalf of the input Git repositories.
/// </summary>
internal sealed class ReferencePlatform
{
    private readonly Dictionary<string, (ManagedFile Info, MetadataReference Image)> _platform =
        new(StringComparer.OrdinalIgnoreCase);

    internal SortedDictionary<string, string> Digests { get; } = new(StringComparer.Ordinal);

    internal static ManagedFile Describe(byte[] bytes, bool shared)
    {
        using var reader = new PEReader(new MemoryStream(bytes, writable: false));
        var metadata = reader.GetMetadataReader();
        var identity = metadata.GetAssemblyDefinition();
        return new(metadata.GetString(identity.Name), identity.Version, BindingCatalog.Hash(bytes), shared);
    }

    internal static ReferencePlatform Read(string packs)
    {
        var result = new ReferencePlatform();
        var root = Path.GetFullPath(packs);
        var version = Environment.Version;
        foreach (string pack in new[] { "Microsoft.NETCore.App.Ref", "Microsoft.AspNetCore.App.Ref" })
        {
            string folder = $"{pack}/{version}/ref/net{version.Major}.{version.Minor}";
            string absolute = BindingCatalog.LocalPath(root, folder, directory: true);
            var files = Directory.GetFiles(absolute, "*.dll").Order(StringComparer.Ordinal).ToArray();
            if (files.Length == 0) throw new InvalidDataException("No managed reference pack for " + pack);
            foreach (string file in files)
            {
                string key = folder + "/" + Path.GetFileName(file);
                byte[] bytes = File.ReadAllBytes(BindingCatalog.LocalFile(root, key));
                var info = Describe(bytes, true);
                if (Path.GetFileNameWithoutExtension(file) != info.Name || result._platform.ContainsKey(info.Name))
                    throw new InvalidDataException("Unexpected platform assembly name in " + pack);
                result.Digests.Add(key, info.Fingerprint);
                result._platform.Add(info.Name, (info, MetadataReference.CreateFromImage(bytes, filePath: key)));
            }
        }
        return result;
    }

    internal static bool PreferPackage(ManagedFile platform, ManagedFile restored)
    {
        if (!StringComparer.OrdinalIgnoreCase.Equals(platform.Name, restored.Name)
            || !platform.Shared || restored.Shared)
            throw new InvalidDataException("Expected matching assembly names and sources.");
        return restored.Version > platform.Version;
    }

    internal IEnumerable<MetadataReference> Resolve(IEnumerable<(ManagedFile Info, MetadataReference Image)> packages)
    {
        var selected = new Dictionary<string, (ManagedFile Info, MetadataReference Image)>(
            _platform, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in packages)
        {
            if (!selected.TryGetValue(entry.Info.Name, out var previous) ||
                PreferPackage(previous.Info, entry.Info))
                selected[entry.Info.Name] = entry;
        }
        return selected.Values.Select(v => v.Image);
    }
}
