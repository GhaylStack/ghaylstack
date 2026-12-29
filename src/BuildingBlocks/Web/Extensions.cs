using GhaylStack.Framework.Caching;
using GhaylStack.Framework.Jobs;
using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Web.Auth;
using GhaylStack.Framework.Web.Cors;
using GhaylStack.Framework.Web.Exceptions;
using GhaylStack.Framework.Web.FeatureFlags;
using GhaylStack.Framework.Web.Frontend;
using GhaylStack.Framework.Web.Health;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Localization;
using GhaylStack.Framework.Web.Mediator.Behaviors;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Framework.Web.Observability.Logging.Serilog;
using GhaylStack.Framework.Web.Observability.OpenTelemetry;
using GhaylStack.Framework.Web.OpenApi;
using GhaylStack.Framework.Web.Origin;
using GhaylStack.Framework.Web.RateLimiting;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Framework.Web.Security;
using GhaylStack.Framework.Web.Sse;
using GhaylStack.Framework.Web.Versioning;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using System.IO.Compression;

namespace GhaylStack.Framework.Web;

/// <summary>Composes shared services and HTTP middleware for GhaylStack hosts.</summary>
public static partial class Extensions
{
    public static IHostApplicationBuilder AddGhaylPlatform(
        this IHostApplicationBuilder builder, Action<GhaylPlatformOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new GhaylPlatformOptions();
        configure?.Invoke(options);

        PermissionConstants.Register(SystemPermissions.All);
        builder.AddGhaylLogging();
        if (options.EnableOpenTelemetry)
        {
            builder.AddGhaylOpenTelemetry();
        }

        var services = builder.Services;
        var configuration = builder.Configuration;
        services.AddGhaylDatabaseOptions(configuration);
        services.AddGhaylRateLimiting(configuration);
        services.AddGhaylVersioning();
        services.AddGhaylLocalization(configuration);
        RegisterRequestServices(services, configuration);
        ProxyTrust.Register(services, configuration);
        RegisterFeatures(services, configuration, options);
        return builder;
    }

    public static WebApplication UseGhaylPlatform(
        this WebApplication app, Action<GhaylPipelineOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        var options = new GhaylPipelineOptions();
        configure?.Invoke(options);

        PlatformHttp.ConfigureTransport(app, options);
        app.UseGhaylJobDashboard(app.Configuration);
        app.UseRouting();
        if (PlatformHttp.DocumentsEnabled(app.Configuration, options.UseOpenApi))
        {
            app.UseGhaylOpenApi();
        }

        app.UseAuthentication();
        app.UseGhaylLocalization();
        app.UseModuleMiddlewares();
        app.UseGhaylRateLimiting();
        if (options.UseQuotas)
        {
            app.UseGhaylQuotas();
        }

        app.UseAuthorization();
        app.UseMiddleware<CurrentUserMiddleware>();
        MapPlatformEndpoints(app, options);
        return app;
    }

    private static void RegisterRequestServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<CurrentUserMiddleware>();
        services.AddScoped<IFrontendOriginResolver, FrontendOriginResolver>();
        services.Configure<FrontendOptions>(configuration.GetSection(nameof(FrontendOptions)));
        services.Configure<OriginOptions>(configuration.GetSection(nameof(OriginOptions)));
        services.Configure<SecurityHeadersOptions>(configuration.GetSection(nameof(SecurityHeadersOptions)));

        services.AddResponseCompression(static compression =>
        {
            compression.EnableForHttps = true;
            compression.Providers.Add<BrotliCompressionProvider>();
            compression.Providers.Add<GzipCompressionProvider>();
        });
        services.Configure<BrotliCompressionProviderOptions>(static brotli => brotli.Level = CompressionLevel.Fastest);

        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddProblemDetails();
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
    }

    private static void RegisterFeatures(
        IServiceCollection services, IConfiguration configuration, GhaylPlatformOptions options)
    {
        var health = services.AddHealthChecks();
        health.AddCheck("self", static () => HealthCheckResult.Healthy());
        if (options.EnableJobs)
        {
            services.AddGhaylJobs();
            health.AddCheck<HangfireHealthCheck>("hangfire");
        }

        if (options.EnableCaching)
        {
            services.AddGhaylCaching(configuration);
            if (!string.IsNullOrWhiteSpace(configuration["CachingOptions:Redis"]))
            {
                health.AddCheck<RedisHealthCheck>("redis");
            }
        }

        if (PlatformHttp.CorsEnabled(configuration, options.EnableCors))
        {
            services.AddGhaylCors(PlatformHttp.CorsConfiguration(configuration));
        }

        if (PlatformHttp.DocumentsEnabled(configuration, options.EnableOpenApi))
        {
            services.AddGhaylOpenApi(configuration);
        }

        if (options.EnableIdempotency)
        {
            services.AddGhaylIdempotency(configuration);
        }

        if (options.EnableMailing)
        {
            services.AddGhaylMailing();
        }

        if (options.EnableFeatureFlags)
        {
            services.AddGhaylFeatureFlags(configuration);
        }

        if (options.EnableSse)
        {
            services.AddGhaylSse();
        }

        if (options.EnableRealtime)
        {
            services.AddGhaylRealtime(configuration);
        }

        if (options.EnableQuotas)
        {
            services.AddGhaylQuotas(configuration);
        }
    }

    private static void MapPlatformEndpoints(WebApplication app, GhaylPipelineOptions options)
    {
        if (options.MapModules)
        {
            app.MapModules();
        }

        app.MapGhaylHealthEndpoints();
        if (options.MapSseEndpoints)
        {
            app.MapGhaylSseEndpoints();
        }

        if (options.MapRealtime)
        {
            app.MapGhaylRealtime();
        }
    }
}
