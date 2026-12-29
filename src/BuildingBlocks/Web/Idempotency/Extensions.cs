using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Caching;
using GhaylStack.Framework.Core.Common;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Identity.Claims;
using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Web.Idempotency;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1724", Justification = "Existing callers use the fully qualified Extensions class.")]
public static class Extensions
{
    public static IServiceCollection AddGhaylIdempotency(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<IdempotencyOptions>()
            .Bind(configuration.GetSection(nameof(IdempotencyOptions)))
            .Validate(settings => !string.IsNullOrWhiteSpace(settings.HeaderName),
                "HeaderName is required")
            .Validate(settings => settings.MaxKeyLength > 0,
                "MaxKeyLength must be greater than zero")
            .Validate(settings => settings.DefaultTtl > TimeSpan.Zero,
                "DefaultTtl must be greater than zero")
            .Validate(settings => settings.ReservationTtl > TimeSpan.Zero,
                "ReservationTtl must be greater than zero")
            .Validate(settings => settings.ReservationTtl <= settings.DefaultTtl,
                "ReservationTtl must not exceed DefaultTtl")
            .ValidateOnStart();
        return services;
    }

    // Public compatibility entry point for existing hosts.
    public static IServiceCollection AddHeroIdempotency(this IServiceCollection services, IConfiguration configuration)
        => services.AddGhaylIdempotency(configuration);
}

internal static class IdempotencyBindings
{
    internal static string Entry(string tenantId, string key) => CacheKeys.IdempotencyEntry(tenantId, key);

    internal static string Prefix(IServiceProvider services)
    {
        var configuration = services.GetService<IConfiguration>();
        return RedisKeyPrefix.Normalize(configuration?[RedisKeyPrefix.ConfigurationKey]
            ?? services.GetService<IOptions<CachingOptions>>()?.Value.KeyPrefix);
    }

    internal static bool ExpectsRedis(IServiceProvider services)
    {
        var configuration = services.GetService<IConfiguration>();
        return !string.IsNullOrWhiteSpace(configuration?[$"{nameof(CachingOptions)}:{nameof(CachingOptions.Redis)}"]);
    }

    internal static IStringLocalizer? Messages(IServiceProvider services) =>
        services.GetService<IStringLocalizer<SharedResources>>();

    internal static (string? Tenant, string? Caller, bool Authenticated) Resolve(HttpContext http)
    {
        var services = http.RequestServices;
        var tenant = services.GetService<IMultiTenantContextAccessor<AppTenantInfo>>()?.MultiTenantContext.TenantInfo?.Id
            ?? services.GetService<IMultiTenantContextAccessor>()?.MultiTenantContext.TenantInfo?.Id;
        var identity = http.User.Identities.FirstOrDefault(static candidate => candidate.IsAuthenticated);
        if (identity is null)
        {
            return (tenant, null, false);
        }

        // Do not mix a subject from one identity with a tenant supplied by a different one.
        var principal = new ClaimsPrincipal(identity);
        var caller = principal.GetUserId() ?? principal.FindFirstValue("sub") ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return (string.IsNullOrWhiteSpace(tenant) ? principal.GetTenant() : tenant, caller, true);
    }
}
