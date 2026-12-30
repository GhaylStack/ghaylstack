using System.Xml;
using System.Xml.Linq;

namespace SourceAudit;

internal sealed record SourceLinks(string[] Paths, string[] Unresolved)
{
    /// <summary>
    /// Resolve explicit links into the immutable Git file list only. Never
    /// evaluate imports, substitutions or conditions from either source.
    /// </summary>
    internal static SourceLinks Read(Input project, IReadOnlyDictionary<string, Input> sources)
    {
        using var reader = XmlReader.Create(new MemoryStream(project.Bytes),
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var links = new SortedSet<string>(StringComparer.Ordinal);
        var unknown = new List<string>();
        foreach (var node in XDocument.Load(reader).Descendants().Where(x => x.Name.LocalName == "Compile"))
        {
            string? include = (string?)node.Attribute("Include");
            if (include == null)
            {
                if (node.Attribute("Remove") is { } remove) unknown.Add("Remove " + remove.Value);
                continue;
            }
            string? exclusions = (string?)node.Attribute("Exclude");
            if (node.Attribute("Condition") != null || node.Parent?.Attribute("Condition") != null ||
                include.IndexOfAny(['$', '%', ';', ':', '?']) >= 0)
            {
                unknown.Add(include);
                continue;
            }
            string path = include.Replace('\\', '/');
            const string Recursive = "/**/*.cs";
            bool glob = path.EndsWith(Recursive, StringComparison.Ordinal);
            if (glob) path = path[..^Recursive.Length];
            var excluded = new List<string>();
            if (exclusions != null)
            {
                foreach (string item in exclusions.Replace('\\', '/').Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!glob || !item.StartsWith(path + "/", StringComparison.Ordinal) ||
                        item.IndexOfAny(['$', '%', ':', '?']) >= 0 ||
                        item[(path.Length + 1)..].Split('/').Any(x => x is "" or "." or "..") ||
                        (item.Contains('*') && (!item.EndsWith("/**", StringComparison.Ordinal) || item[..^2].Contains('*'))))
                    {
                        unknown.Add("Exclude " + item);
                        continue;
                    }
                    excluded.Add(item[(path.Length + 1)..]);
                }
            }
            var parts = project.Path.Split('/').SkipLast(1).ToList();
            bool valid = true;
            foreach (string piece in path.Split('/'))
            {
                if (piece == ".") continue;
                if (piece.Length == 0 || piece.Contains('*') || piece == ".." && parts.Count == 0)
                {
                    valid = false;
                    break;
                }
                if (piece == "..") parts.RemoveAt(parts.Count - 1);
                else parts.Add(piece);
            }
            string key = string.Join("/", parts);
            if (!valid || key.Length == 0) unknown.Add(include);
            else if (glob)
            {
                string[] matches = sources.Keys.Where(p => p.StartsWith(key + "/", StringComparison.Ordinal))
                    .Where(p => !excluded.Any(x => x.EndsWith("/**", StringComparison.Ordinal)
                        ? p.StartsWith(key + "/" + x[..^2], StringComparison.Ordinal)
                        : p == key + "/" + x)).ToArray();
                if (matches.Length > 0) links.UnionWith(matches);
                else unknown.Add(include);
            }
            else if (sources.ContainsKey(key)) links.Add(key);
            else unknown.Add(include);
        }
        return new([.. links], [.. unknown]);
    }
}
