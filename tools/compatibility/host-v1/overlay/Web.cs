// Historical assembly adapter for an isolated migration build. Excluded from product packaging.
#nullable enable
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;

namespace GhaylStack.Framework.Web.Cors
{
    public static partial class Extensions
    {
        public static IServiceCollection AddHeroCors(this IServiceCollection services, IConfiguration configuration) =>
            services.AddGhaylCors(configuration);

        public static void UseHeroCors(this WebApplication app) =>
            app.UseGhaylCors();
    }
}

namespace GhaylStack.Framework.Web.FeatureFlags
{
    public static partial class Extensions
    {
        public static IServiceCollection AddHeroFeatureFlags(this IServiceCollection services, IConfiguration configuration) =>
            services.AddGhaylFeatureFlags(configuration);
    }
}

namespace GhaylStack.Framework.Web.Health
{
    public static partial class HealthEndpoints
    {
        public static IEndpointRouteBuilder MapHeroHealthEndpoints(this IEndpointRouteBuilder app) =>
            app.MapGhaylHealthEndpoints();
    }
}

namespace GhaylStack.Framework.Web.HttpResilience
{
    public static partial class Extensions
    {
        public static IHttpClientBuilder AddHeroResilience(this IHttpClientBuilder builder, IConfiguration configuration) =>
            builder.AddGhaylResilience(configuration);
    }
}

namespace GhaylStack.Framework.Web.Idempotency
{
    public static partial class Extensions
    {
        public static IServiceCollection AddHeroIdempotency(this IServiceCollection services, IConfiguration configuration) =>
            services.AddGhaylIdempotency(configuration);
    }
}

namespace GhaylStack.Framework.Web.Observability.Logging.Serilog
{
    public static partial class Extensions
    {
        public static IHostApplicationBuilder AddHeroLogging(this IHostApplicationBuilder builder) =>
            builder.AddGhaylLogging();
    }
}

namespace GhaylStack.Framework.Web.Observability.OpenTelemetry
{
    public static partial class Extensions
    {
        public static IHostApplicationBuilder AddHeroOpenTelemetry(this IHostApplicationBuilder builder) =>
            builder.AddGhaylOpenTelemetry();
    }
}

namespace GhaylStack.Framework.Web.OpenApi
{
    public static partial class Extensions
    {
        public static IServiceCollection AddHeroOpenApi(this IServiceCollection services, IConfiguration configuration) =>
            services.AddGhaylOpenApi(configuration);

        public static void UseHeroOpenApi(this WebApplication app, string openApiPath = "/openapi/{documentName}.json") =>
            app.UseGhaylOpenApi(openApiPath);
    }
}

namespace GhaylStack.Framework.Web
{
    public static partial class Extensions
    {
        public static IHostApplicationBuilder AddHeroPlatform(this IHostApplicationBuilder builder, Action<GhaylPlatformOptions>? configure = null)
        {
            ArgumentNullException.ThrowIfNull(builder);
            const string channel = "RealtimeOptions:UnprefixedChannel";
            builder.Configuration[channel] ??= "fsh-signalr";
            return builder.AddGhaylPlatform(configure);
        }

        public static WebApplication UseHeroPlatform(this WebApplication app, Action<GhaylPipelineOptions>? configure = null) =>
            app.UseGhaylPlatform(configure);
    }
}

namespace GhaylStack.Framework.Web.Realtime
{
    public static partial class HeroRealtimeExtensions
    {
        public static IServiceCollection AddHeroRealtime(this IServiceCollection services, IConfiguration configuration)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(configuration);
            const string channel = "RealtimeOptions:UnprefixedChannel";
            if (configuration[channel] is not null)
            {
                return services.AddGhaylRealtime(configuration);
            }

            var overlay = new ConfigurationBuilder().AddConfiguration(configuration)
                .AddInMemoryCollection(new Dictionary<string, string?> { [channel] = "fsh-signalr" }).Build();
            using var lifetime = overlay as IDisposable;
            return services.AddGhaylRealtime(overlay);
        }

        public static IEndpointRouteBuilder MapHeroRealtime(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGhaylRealtime();
    }
}

namespace GhaylStack.Framework.Web.Security
{
    public static partial class SecurityExtensions
    {
        public static IApplicationBuilder UseHeroSecurityHeaders(this IApplicationBuilder app) =>
            app.UseGhaylSecurityHeaders();
    }
}

namespace GhaylStack.Framework.Web.Sse
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1724", Justification = "This isolated overlay must bind the previous declaring type.")]
    public static partial class Extensions
    {
        public static IServiceCollection AddHeroSse(this IServiceCollection services) =>
            services.AddGhaylSse();
    }
}

namespace GhaylStack.Framework.Web.Sse
{
    public static partial class SseEndpoints
    {
        public static IEndpointRouteBuilder MapHeroSseEndpoints(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGhaylSseEndpoints();
    }
}
