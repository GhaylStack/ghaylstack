using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace SourceAudit;

internal sealed record Input(string Path, string Blob, byte[] Bytes)
{
    public string Sha256 { get; } = Convert.ToHexStringLower(SHA256.HashData(Bytes));
}

internal sealed record GitSnapshot(string Commit, List<Input> Files, List<string> Unsupported)
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly string[] Extensions = [".cs", ".csproj", ".props", ".targets"];

    public static GitSnapshot Read(string repository, string revision)
    {
        string sha = ReadString(repository, "rev-parse", "--verify", "--end-of-options", revision + "^{commit}").Trim();
        var listed = new List<(string Path, string Blob)>();
        var unsupported = new List<string>();
        var entries = ReadString(repository, "ls-tree", "--full-tree", "-r", "-z", sha);
        foreach (string entry in entries.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            int tab = entry.IndexOf('\t');
            string path = entry[(tab + 1)..];
            string[] meta = entry[..tab].Split(' ');
            if (meta[1] == "commit")
            {
                unsupported.Add(path);
                continue;
            }
            if (!Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                continue;
            if (meta[0] is "100644" or "100755" && meta[1] == "blob")
                listed.Add((path, meta[2]));
            else
                unsupported.Add(path);
        }

        // Feed only resolved Git object IDs to cat-file. Preserve raw bytes,
        // including BOM and line endings. Do not checkout or run textconv filters.
        using var git = Start(repository, "cat-file", "--batch");
        var ids = listed.Select(f => f.Blob).Distinct().ToArray();
        var send = Task.Run(async () =>
        {
            foreach (string id in ids)
                await git.StandardInput.WriteAsync(id + "\n");
            git.StandardInput.Close();
        });
        using var stream = new BufferedStream(git.StandardOutput.BaseStream);
        var objects = new Dictionary<string, byte[]>();
        foreach (string id in ids)
        {
            var header = new StringBuilder();
            int b;
            while ((b = stream.ReadByte()) is >= 0 and not '\n' && header.Length < 200)
                header.Append((char)b);
            string[] fields = header.ToString().Split(' ');
            if (b != '\n' || fields.Length != 3 || fields[0] != id || fields[1] != "blob")
                throw new InvalidDataException("Incomplete Git blob stream for " + id);
            byte[] bytes = new byte[int.Parse(fields[2], CultureInfo.InvariantCulture)];
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != '\n')
                throw new InvalidDataException("Truncated Git blob " + id);
            objects[id] = bytes;
        }
        send.GetAwaiter().GetResult();
        Check(git);
        return new(sha, listed.Select(x => new Input(x.Path, x.Blob, objects[x.Blob])).ToList(), unsupported);
    }

    private static Process Start(string cwd, params string[] args)
    {
        ProcessStartInfo command = new("git")
        {
            WorkingDirectory = Path.GetFullPath(cwd),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = StrictUtf8
        };
        command.Environment["GIT_NO_REPLACE_OBJECTS"] = "1";
        command.ArgumentList.Add("--no-lazy-fetch");
        foreach (string argument in args) command.ArgumentList.Add(argument);
        return Process.Start(command) ?? throw new IOException("Unable to start Git.");
    }

    private static string ReadString(string cwd, params string[] args)
    {
        using var process = Start(cwd, args);
        process.StandardInput.Close();
        string text = process.StandardOutput.ReadToEnd();
        Check(process);
        return text;
    }

    private static void Check(Process process)
    {
        process.WaitForExit();
        if (process.ExitCode != 0) throw new IOException("Git failed with exit " + process.ExitCode);
    }
}

internal sealed record Edge(string Kind, string Include, string? Version, string? Condition, string? ResolvedProject);
internal sealed record Project(string Path, string Blob, string Sha256, List<Edge> Edges, bool InvalidXml);

internal static class DirectGraph
{
    // Inventory declarations without evaluating MSBuild or executing project tasks.
    public static IEnumerable<Project> Read(GitSnapshot snapshot)
    {
        var names = snapshot.Files.Select(x => x.Path).ToHashSet(StringComparer.Ordinal);
        foreach (var file in snapshot.Files.Where(f => !f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            var edges = new List<Edge>();
            bool invalid = false;
            try
            {
                using var xml = XmlReader.Create(new MemoryStream(file.Bytes), new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null
                });
                foreach (var item in XDocument.Load(xml).Descendants())
                {
                    string kind = item.Name.LocalName;
                    if (kind is not ("ProjectReference" or "PackageReference" or "PackageVersion" or "FrameworkReference"))
                        continue;
                    string? include = (string?)item.Attribute("Include") ?? (string?)item.Attribute("Update");
                    if (include is null) continue;
                    string? version = (string?)item.Attribute("Version") ?? (string?)item.Element(item.Name.Namespace + "Version");
                    string? condition = (string?)item.Attribute("Condition") ?? (string?)item.Parent?.Attribute("Condition");
                    string? resolved = kind == "ProjectReference" ? Resolve(file.Path, include, names) : null;
                    edges.Add(new Edge(kind, include, version, condition, resolved));
                }
            }
            catch (XmlException)
            {
                invalid = true;
            }
            yield return new Project(file.Path, file.Blob, file.Sha256, edges, invalid);
        }
    }

    private static string? Resolve(string from, string reference, HashSet<string> names)
    {
        var parts = from.Split('/').SkipLast(1).ToList();
        foreach (string part in reference.Replace('\\', '/').Split('/'))
        {
            if (part == "..")
            {
                if (parts.Count == 0) return null;
                parts.RemoveAt(parts.Count - 1);
            }
            else if (part != ".") parts.Add(part);
        }
        string path = string.Join('/', parts);
        return names.Contains(path) ? path : null;
    }
}
