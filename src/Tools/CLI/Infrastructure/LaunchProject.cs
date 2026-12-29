using System.Text.Json;

namespace GhaylStack.CLI.Infrastructure;

internal sealed record LaunchProject(string DirectoryPath, string Api, string? AppHost)
{
    internal static LaunchProject Discover(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl))
        {
            throw new ArgumentException("Provide a valid project directory.", nameof(path));
        }

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        string source = Path.Combine(root, "src");
        string host = Path.Combine(source, "Host");
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Project directory '{root}' does not exist.");
        }

        if (!Directory.Exists(host))
        {
            throw new DirectoryNotFoundException($"Not a generated GhaylStack project. Missing src/Host in '{root}'.");
        }

        string[] matches = Directory.GetFiles(source, "*.slnx", SearchOption.TopDirectoryOnly);
        if (matches.Length != 1)
        {
            throw new InvalidDataException("Expected exactly one solution file in src/*.slnx.");
        }

        string name = Path.GetFileNameWithoutExtension(matches[0]);
        string api = ProjectFile(host, name + ".Api");
        if (name.Length == 0 || !File.Exists(api))
        {
            throw new FileNotFoundException($"Missing API project '{api}'.");
        }

        string[] candidates = Directory.GetDirectories(host, "*.AppHost", SearchOption.TopDirectoryOnly);
        if (candidates.Length == 0)
        {
            return new(root, api, null);
        }

        string appHost = ProjectFile(host, name + ".AppHost");
        if (candidates.Length != 1 || !File.Exists(appHost))
        {
            throw new InvalidDataException($"Incomplete or ambiguous AppHost. Expected only {name}.AppHost and its matching project.");
        }

        return new(root, api, appHost);
    }

    private static string ProjectFile(string host, string stem) => Path.Combine(host, stem, stem + ".csproj");

    internal (string Tool, string[] Arguments) Command()
    {
        string script = Path.Combine(DirectoryPath, "run-local.ps1");
        if (OperatingSystem.IsWindows() && AppHost is not null && File.Exists(script))
        {
            return ("powershell.exe", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script]);
        }

        return (GhaylConstants.Dotnet, ["run", "--project", AppHost ?? Api, "--launch-profile", "https"]);
    }

    internal async Task<HashSet<int>> RequiredPortsAsync(CancellationToken cancellationToken)
    {
        var ports = new HashSet<int>();
        await ScanAsync(Api, ports, cancellationToken).ConfigureAwait(false);
        if (AppHost is not null)
        {
            await ScanAsync(AppHost, ports, cancellationToken).ConfigureAwait(false);
            if (Directory.Exists(Path.Combine(DirectoryPath, GhaylConstants.Admin)))
            {
                ports.Add(5173);
            }

            if (Directory.Exists(Path.Combine(DirectoryPath, GhaylConstants.Dashboard)))
            {
                ports.Add(5174);
            }
        }

        return ports;
    }

    private static async Task ScanAsync(string project, HashSet<int> ports, CancellationToken cancellationToken)
    {
        string settings = Path.Combine(Path.GetDirectoryName(project)!, "Properties", "launchSettings.json");
        if (!File.Exists(settings))
        {
            return;
        }

        var options = new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        };
        using var input = File.OpenRead(settings);
        try
        {
            using var document = await JsonDocument.ParseAsync(input, options, cancellationToken)
                .ConfigureAwait(false);
            if (document.RootElement.TryGetProperty("profiles", out var profiles) &&
                profiles.TryGetProperty("https", out var profile))
            {
                CollectPorts(profile, ports);
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException($"Invalid JSON or HTTPS profile in '{settings}'.", e);
        }
    }

    private static void CollectPorts(JsonElement profile, HashSet<int> ports)
    {
        if (profile.TryGetProperty("applicationUrl", out var urls))
        {
            AddUrls(urls.GetString(), ports);
        }

        if (profile.TryGetProperty("environmentVariables", out var variables))
        {
            var endpoints = variables.EnumerateObject().Where(entry =>
                entry.Name.StartsWith("ASPIRE_", StringComparison.OrdinalIgnoreCase) &&
                entry.Name.EndsWith("_ENDPOINT_URL", StringComparison.OrdinalIgnoreCase));
            foreach (var entry in endpoints)
            {
                AddUrls(entry.Value.GetString(), ports);
            }
        }
    }

    private static void AddUrls(string? urls, HashSet<int> ports)
    {
        if (urls is null)
        {
            return;
        }

        foreach (string item in urls.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (Uri.TryCreate(item, UriKind.Absolute, out var url) && url.Port > 0)
            {
                ports.Add(url.Port);
            }
        }
    }
}
