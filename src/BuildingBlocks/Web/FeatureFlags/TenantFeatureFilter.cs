using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Configuration;
using Microsoft.FeatureManagement;

namespace GhaylStack.Framework.Web.FeatureFlags;

[FilterAlias("Tenant")]
public sealed class TenantFeatureFilter(
    IHttpContextAccessor httpContextAccessor,
    IMultiTenantContextAccessor<AppTenantInfo>? tenantContextAccessor = null) : IFeatureFilter
{
    public Task<bool> EvaluateAsync(FeatureFilterEvaluationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var http = httpContextAccessor?.HttpContext;
        var tenant = tenantContextAccessor?.MultiTenantContext?.TenantInfo?.Id;
        if (http?.User.Identities.Any(identity => identity.IsAuthenticated) == true)
        {
            var claims = http.User.Identities.Where(identity => identity.IsAuthenticated)
                .SelectMany(identity => identity.FindAll(ClaimConstants.Tenant))
                .Take(2).ToArray();
            if (claims.Length != 1 || !string.Equals(claims[0].Value, tenant, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }
        }
        else if (string.IsNullOrWhiteSpace(tenant) && http is not null && IsPublicDiscovery(http))
        {
            // Anonymous discovery can use a hint. A feature flag never grants a permission.
            var hints = http.Request.Headers[MultitenancyConstants.Identifier];
            tenant = hints.Count == 1 ? hints[0] : null;
        }

        var allowed = !string.IsNullOrWhiteSpace(tenant)
            && context.Parameters?.GetSection("AllowedTenants").GetChildren()
                .Any(item => string.Equals(item.Value, tenant, StringComparison.OrdinalIgnoreCase)) == true;
        return Task.FromResult(allowed);
    }

    private static bool IsPublicDiscovery(HttpContext http) =>
        HttpMethods.IsGet(http.Request.Method)
        && http.GetEndpoint() is RouteEndpoint route
        && route.Metadata.GetMetadata<IAllowAnonymous>() is not null
        && route.RoutePattern.PathSegments.Any(segment =>
            segment.Parts is [RoutePatternLiteralPart part]
            && part.Content.Equals("tenants", StringComparison.OrdinalIgnoreCase));
}
