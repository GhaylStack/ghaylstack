using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FeatureManagement;

namespace GhaylStack.Framework.Web.FeatureFlags;

/// <summary>Hides an endpoint while its feature is disabled for this request.</summary>
public sealed class FeatureGateEndpointFilter(string featureName) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var features = context.HttpContext.RequestServices.GetRequiredService<IFeatureManager>();
        if (await features.IsEnabledAsync(featureName).ConfigureAwait(false))
        {
            return await next(context).ConfigureAwait(false);
        }

        return TypedResults.NotFound();
    }
}

public static class FeatureGateExtensions
{
    /// <summary>Adds a request-time feature check to the current route.</summary>
    public static RouteHandlerBuilder RequireFeature(this RouteHandlerBuilder builder, string featureName)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEndpointFilter(new FeatureGateEndpointFilter(featureName));
    }
}
