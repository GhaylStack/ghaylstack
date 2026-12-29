using Microsoft.AspNetCore.Builder;

namespace GhaylStack.Framework.Shared.Identity.Authorization;

public static class EndpointExtensions
{
    public static TBuilder RequirePermission<TBuilder>(
        this TBuilder endpointConventionBuilder,
        string requiredPermission,
        params string[] additionalRequiredPermissions)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(endpointConventionBuilder);
        endpointConventionBuilder.Add(endpoint =>
            endpoint.Metadata.Add(new RequiredPermissionAttribute(requiredPermission, additionalRequiredPermissions)));
        return endpointConventionBuilder;
    }
}
