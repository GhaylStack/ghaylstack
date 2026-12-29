namespace GhaylStack.CLI.Infrastructure;

internal sealed record TemplateInventory(string? Version, bool Local)
{
    internal bool Found => Local || Version is not null;

    internal string Label => Local ? "local" : Version ?? "not installed";

    private bool Compatible => Local ||
        (Version is not null && !VersionComparer.HasUpdate(Version, CliVersion.Current));

    internal static async Task<TemplateInventory> ReadAsync(CancellationToken cancellationToken)
    {
        var result = await ProcessRunner.QueryAsync(GhaylConstants.Dotnet, ["new", "uninstall"],
            cancellationToken).ConfigureAwait(false);
        return Parse(result.Success ? result.Output : string.Empty);
    }

    // The inventory groups indented details under each package ID or local mount path.
    // Version numbers from neighbouring template packages must not be attributed to ours.
    internal static TemplateInventory Parse(string inventory)
    {
        string? installed = null;
        int depth = -1;
        bool package = false;
        bool mount = false;
        foreach (string row in inventory.Split('\n'))
        {
            string value = row.Trim();
            if (value.Length == 0)
            {
                continue;
            }

            int indentation = row.Length - row.TrimStart().Length;
            if (depth < 0 || indentation <= depth)
            {
                package = value.Equals(GhaylConstants.Template, StringComparison.OrdinalIgnoreCase);
                mount = Path.IsPathFullyQualified(value) || value.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase);
                depth = package || mount ? indentation : -1;
                continue;
            }

            if (package && value.StartsWith("Version:", StringComparison.OrdinalIgnoreCase))
            {
                string version = value["Version:".Length..].Trim();
                if (VersionComparer.HasUpdate(installed, version))
                {
                    installed = version;
                }
            }

            if (mount && AdvertisesStarter(value))
            {
                return new(null, true);
            }
        }

        return new(installed, false);
    }

    private static bool AdvertisesStarter(string line)
    {
        int open = line.IndexOf('(', StringComparison.Ordinal);
        int close = line.IndexOf(')', StringComparison.Ordinal);
        if (open < 0 || close <= open || !line.StartsWith("GhaylStack", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] aliases = line[(open + 1)..close].Split(',', StringSplitOptions.TrimEntries);
        return aliases.Contains("ghaylstack", StringComparer.OrdinalIgnoreCase);
    }

    internal static async Task<bool> EnsureAsync(CancellationToken cancellationToken)
    {
        if ((await ReadAsync(cancellationToken).ConfigureAwait(false)).Compatible)
        {
            return true;
        }

        string package = $"{GhaylConstants.Template}@{CliVersion.Current}";
        Terminal.Write($"Installing starter {package}.");
        var install = await ProcessRunner.QueryAsync(GhaylConstants.Dotnet,
            ["new", "install", package], cancellationToken).ConfigureAwait(false);
        if (install.Success && (await ReadAsync(cancellationToken).ConfigureAwait(false)).Compatible)
        {
            return true;
        }

        if (!install.Success)
        {
            Terminal.Warn(install.Details);
        }

        Terminal.Error($"A compatible starter is required. Install it with dotnet new install {package}.");
        return false;
    }
}
