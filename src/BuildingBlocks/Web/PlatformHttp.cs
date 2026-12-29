using GhaylStack.Framework.Web.Cors;
using GhaylStack.Framework.Web.Frontend;
using GhaylStack.Framework.Web.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Web;

internal static partial class PlatformHttp
{
    private const string AllowAll = "CorsOptions:AllowAll";

    public static bool CorsEnabled(IConfiguration configuration, bool enabled) =>
        enabled && (configuration.GetValue<bool>(AllowAll) ||
                    configuration.GetSection("CorsOptions:AllowedOrigins").Get<string[]>() is { Length: > 0 });

    public static IConfiguration CorsConfiguration(IConfiguration configuration)
    {
        if (configuration[AllowAll] is not null)
        {
            return configuration;
        }

        // The CORS options type defaults to allow-all. An origins list alone grants only those origins.
        return new ConfigurationBuilder()
            .AddConfiguration(configuration)
            .AddInMemoryCollection([new KeyValuePair<string, string?>(AllowAll, "false")])
            .Build();
    }

    public static bool DocumentsEnabled(IConfiguration configuration, bool enabled) =>
        enabled && configuration.GetValue("OpenApiOptions:Enabled", true);

    public static void ConfigureTransport(WebApplication app, GhaylPipelineOptions options)
    {
        ReportOrigins(app.Logger, app.Services.GetRequiredService<IOptions<FrontendOptions>>().Value);
        app.UseExceptionHandler();
        app.UseForwardedHeaders();
        app.UseResponseCompression();
        app.UseGhaylSecurityHeaders();

        // Complete browser preflight before the HTTPS redirect or a static file can end the request.
        if (CorsEnabled(app.Configuration, options.UseCors))
        {
            app.UseGhaylCors();
        }

        app.UseHttpsRedirection();
        if (options.ServeStaticFiles)
        {
            options.BeforeStaticFiles?.Invoke(app);
            ServeFiles(app);
        }
    }

    public static void ReportOrigins(ILogger logger, FrontendOptions options)
    {
        var origins = options.AllowedOrigins ?? [];
        var usable = origins.Count(static value => Uri.TryCreate(value?.TrimEnd('/'), UriKind.Absolute, out _));
        if (usable == 0 || usable != origins.Length)
        {
            ReportOriginCounts(logger, usable, origins.Length, origins.Length - usable);
        }

        if (!Uri.TryCreate(options.DefaultOrigin, UriKind.Absolute, out _))
        {
            ReportInvalidDefault(logger);
        }
    }

    private static void ServeFiles(WebApplication app)
    {
        var root = Directory.CreateDirectory(Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"));
        if (app.Environment.WebRootFileProvider is NullFileProvider)
        {
            // The builder looked for a web root before this directory existed.
            var provider = new PhysicalFileProvider(root.FullName);
            app.Lifetime.ApplicationStopped.Register(provider.Dispose);
            app.UseStaticFiles(new StaticFileOptions { FileProvider = provider });
            return;
        }

        app.UseStaticFiles();
    }

    [LoggerMessage(8100, LogLevel.Warning,
        "FrontendOptions:AllowedOrigins has {Usable} usable entries out of {Total}. Discarded {Discarded} entries.")]
    private static partial void ReportOriginCounts(ILogger logger, int usable, int total, int discarded);

    [LoggerMessage(8101, LogLevel.Error, "FrontendOptions:DefaultOrigin must be an absolute URI.")]
    private static partial void ReportInvalidDefault(ILogger logger);
}
