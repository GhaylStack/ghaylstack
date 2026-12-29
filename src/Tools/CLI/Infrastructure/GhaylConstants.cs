using System.Reflection;

namespace GhaylStack.CLI.Infrastructure;

internal static class GhaylConstants
{
    internal const string Tool = "GhaylStack.CLI";
    internal const string Template = "GhaylStack.NET.StarterKit";
    internal const string Docs = "https://ghaylstack.github.io/";
    internal const string Releases = "https://github.com/ghaylstack/ghaylstack/releases";
    internal const string LocalSettings = "appsettings.Development.local.json";
    internal const string DevelopmentSettings = "appsettings.Development.json";
    internal const string DotEnv = "deploy/docker/.env";
    internal const string Admin = "clients/admin";
    internal const string Dashboard = "clients/dashboard";
    internal const string Dotnet = "dotnet";
}

internal static class CliVersion
{
    public static string Current { get; } = ReadVersion();

    private static string ReadVersion()
    {
        Assembly assembly = typeof(CliVersion).Assembly;
        string? label = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(label))
        {
            string plain = label.Split('+', 2)[0];
            if (plain.Length > 0)
            {
                return plain;
            }
        }

        Version? version = assembly.GetName().Version;
        return version is { Build: >= 0 } ? version.ToString(3) : "unknown";
    }
}
