using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Api;

internal static class DevelopmentSettings
{
    private const string LocalFile = "appsettings.Development.local.json";

    public static void AddLocalOverride(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var files = builder.Environment.ContentRootFileProvider;
        if (!builder.Environment.IsDevelopment() || !files.GetFileInfo(LocalFile).Exists)
        {
            return;
        }

        // Keep the default precedence of user secrets, environment variables and command-line arguments.
        var sources = builder.Configuration.Sources;
        var development = sources.OfType<JsonConfigurationSource>().First(source =>
            string.Equals(source.Path, "appsettings.Development.json", StringComparison.OrdinalIgnoreCase));
        sources.Insert(sources.IndexOf(development) + 1, new JsonConfigurationSource
        {
            FileProvider = files,
            Path = LocalFile,
            OnLoadException = _ => throw new InvalidOperationException($"Cannot load {LocalFile}. Check the file and its JSON syntax.")
        });
    }
}
