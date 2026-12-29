using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FeatureManagement;

namespace GhaylStack.Framework.Web.FeatureFlags;

public static partial class Extensions
{
    public static IServiceCollection AddGhaylFeatureFlags(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddHttpContextAccessor();
        services.AddFeatureManagement(configuration.GetSection("FeatureManagement"))
            .AddFeatureFilter<TenantFeatureFilter>();

        return services;
    }
}
