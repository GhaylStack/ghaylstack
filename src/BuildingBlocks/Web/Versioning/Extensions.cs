using System;
using Asp.Versioning;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Web.Versioning;

/// <summary>Configures versioned routes and their API descriptions.</summary>
public static class Extensions
{
    /// <summary>Installs the URL segment policy once in this service collection.</summary>
    public static IServiceCollection AddGhaylVersioning(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        foreach (var descriptor in services)
        {
            if (descriptor.ServiceType == typeof(Registration))
            {
                return services;
            }
        }

        services.AddApiVersioning(static policy =>
        {
            policy.ApiVersionReader = new UrlSegmentApiVersionReader();
            policy.DefaultApiVersion = new ApiVersion(1, 0);
            policy.AssumeDefaultVersionWhenUnspecified = true;
            policy.ReportApiVersions = true;
        }).AddApiExplorer(static explorer =>
        {
            explorer.GroupNameFormat = "'v'VVV";
            explorer.SubstituteApiVersionInUrl = true;
        });

        return services.AddSingleton(new Registration());
    }

    private sealed class Registration { }
}
