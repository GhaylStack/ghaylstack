using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;

namespace GhaylStack.Modules.Billing.Features.v1;

internal sealed class BillingReadScope
{
    public string TenantId { get; }
    public bool IsRoot => string.Equals(TenantId, MultitenancyConstants.Root.Id, StringComparison.Ordinal);

    public BillingReadScope(IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    {
        var id = tenantAccessor.MultiTenantContext?.TenantInfo?.Id;
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new UnauthorizedException("Tenant context is required.")
                .Localized("Error.TenantContextRequired");
        }

        TenantId = id;
    }

    public string Target(string? requestedTenant) =>
        IsRoot && requestedTenant is not null ? requestedTenant : TenantId;

    public bool CanAccess(string owner) =>
        IsRoot || string.Equals(TenantId, owner, StringComparison.Ordinal);

    // A null filter intentionally spans tenants. Only the authenticated root can produce it.
    public string? ListFilter(string? requestedTenant)
    {
        if (!IsRoot)
        {
            return TenantId;
        }

        return string.IsNullOrWhiteSpace(requestedTenant) ? null : requestedTenant;
    }
}
