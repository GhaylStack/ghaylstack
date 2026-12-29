using Asp.Versioning;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Web.Versioning;

public static class Extensions
{
    public static IServiceCollection AddGhaylVersioning(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(entry => entry.ServiceType == typeof(VersioningRegistration)))
        {
            return services;
        }

        services.AddApiVersioning(options =>
        {
            options.ApiVersionReader = new UrlSegmentApiVersionReader();
            options.AssumeDefaultVersionWhenUnspecified = true;
            options.DefaultApiVersion = new ApiVersion(1, 0);
            options.ReportApiVersions = true;
        }).AddApiExplorer(options =>
        {
            options.GroupNameFormat = "'v'VVV";
            options.SubstituteApiVersionInUrl = true;
        });

        return services.AddSingleton(VersioningRegistration.Instance);
    }

    private sealed class VersioningRegistration
    {
        internal static VersioningRegistration Instance { get; } = new();
    }
}
