using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;

namespace GhaylStack.Framework.Quota;

/// <summary>Resolves the configured entitlement, including when billing a tenant exempt from enforcement.</summary>
public sealed class QuotaPlanResolver
{
    private readonly QuotaOptions _options;

    public QuotaPlanResolver(QuotaOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public long ResolveLimit(AppTenantInfo? tenant, QuotaResource resource)
    {
        if (tenant?.QuotaLimits?.TryGetValue(resource, out var limit) == true
            || TryPlan(tenant?.Plan, resource, out limit)
            || TryPlan(_options.DefaultPlan, resource, out limit))
        {
            return limit < 0 ? long.MaxValue : limit;
        }

        return long.MaxValue;
    }

    private bool TryPlan(string? plan, QuotaResource resource, out long limit)
    {
        limit = default;
        return !string.IsNullOrWhiteSpace(plan)
            && _options.Plans.TryGetValue(plan, out var limits)
            && limits.TryGetValue(resource, out limit);
    }
}
