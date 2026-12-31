using System;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FeatureManagement;

namespace GhaylStack.Framework.Web.FeatureFlags;

/// <summary>Registers the feature manager and the request-time tenant filter.</summary>
public static partial class Extensions
{
    /// <summary>Uses the feature switches from the configuration supplied by the host.</summary>
    public static IServiceCollection AddGhaylFeatureFlags(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddHttpContextAccessor();
        services.AddFeatureManagement(configuration.GetSection("FeatureManagement"))
            .AddFeatureFilter<TenantFeatureFilter>();

        return services;
    }
}
