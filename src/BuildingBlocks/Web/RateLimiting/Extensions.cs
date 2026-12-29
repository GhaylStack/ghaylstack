using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using GhaylStack.Framework.Shared.Constants;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Web.RateLimiting;

public static class Extensions
{
    private static readonly PathString[] ProbeRoots = ["/health", "/healthz", "/ready", "/live"];

    public static IServiceCollection AddGhaylRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        if (services.Any(entry => entry.ServiceType == typeof(RateLimitRegistration)))
        {
            return services;
        }

        services.AddOptions<RateLimitingOptions>().Bind(configuration.GetSection(nameof(RateLimitingOptions)));
        services.AddRateLimiter();
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<RateLimitingOptions>>(
            (options, settings) => ConfigureLimits(options, settings.Value));
        return services.AddSingleton(RateLimitRegistration.Instance);
    }

    public static IApplicationBuilder UseGhaylRateLimiting(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.ApplicationServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value.Enabled &&
            app.Properties.TryAdd(typeof(Extensions).FullName!, true))
        {
            app.UseRateLimiter();
        }

        return app;
    }

    private static void ConfigureLimits(RateLimiterOptions options, RateLimitingOptions limits)
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = RejectAsync;
        if (!limits.Enabled)
        {
            return;
        }

        options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
            ByDimension(limits.Tenant, "tenant", context => context.User.FindFirst(ClaimConstants.Tenant)?.Value),
            ByDimension(limits.User, "user", UserId),
            ByDimension(limits.Ip, "ip", RemoteAddress));

        options.AddPolicy("auth", context =>
        {
            var user = UserId(context);
            var key = string.IsNullOrWhiteSpace(user)
                ? $"ip:{RemoteAddress(context) ?? "unknown"}"
                : $"user:{user}";
            return Window(key, limits.Auth);
        });
    }

    private static string? UserId(HttpContext context) => context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

    private static string? RemoteAddress(HttpContext context) => context.Connection.RemoteIpAddress?.ToString();

    private static PartitionedRateLimiter<HttpContext> ByDimension(
        FixedWindowPolicyOptions limits, string prefix, Func<HttpContext, string?> identify) =>
        PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            if (ProbeRoots.Any(root => context.Request.Path.StartsWithSegments(root, StringComparison.OrdinalIgnoreCase)))
            {
                return RateLimitPartition.GetNoLimiter("health");
            }

            var value = identify(context);
            return string.IsNullOrWhiteSpace(value)
                ? RateLimitPartition.GetNoLimiter("anonymous")
                : Window($"{prefix}:{value}", limits);
        });

    private static RateLimitPartition<string> Window(string key, FixedWindowPolicyOptions policy) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            Window = TimeSpan.FromSeconds(policy.WindowSeconds),
            PermitLimit = policy.PermitLimit,
            QueueLimit = policy.QueueLimit,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        });

    private static ValueTask RejectAsync(OnRejectedContext rejected, CancellationToken cancellationToken)
    {
        var http = rejected.HttpContext;
        http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var delay))
        {
            http.Response.Headers.RetryAfter = ((long)delay.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too Many Requests",
            Detail = "Rate limit exceeded. Please retry later.",
            Type = "https://datatracker.ietf.org/doc/html/rfc6585#section-4",
            Instance = http.Request.Path,
            Extensions =
            {
                ["traceId"] = Activity.Current?.TraceId.ToString() ?? http.TraceIdentifier,
                ["correlationId"] = http.Request.Headers["X-Correlation-ID"].FirstOrDefault() ?? http.TraceIdentifier
            }
        };

        return new ValueTask(http.Response.WriteAsJsonAsync(problem, (JsonSerializerOptions?)null,
            "application/problem+json", cancellationToken));
    }

    private sealed class RateLimitRegistration
    {
        internal static RateLimitRegistration Instance { get; } = new();
    }
}
