using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;

namespace GhaylStack.Modules.Multitenancy.Services;

public sealed class FinbuckleEventingDrainScope(
    IMultiTenantContextAccessor<AppTenantInfo> accessor,
    IMultiTenantContextSetter setter) : IEventingDrainScope
{
    public IDisposable Begin(EventingDrainTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (string.IsNullOrWhiteSpace(target.ConnectionString))
        {
            return TenantContextLease<AppTenantInfo>.Unchanged;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(target.TenantId);
        var tenant = new AppTenantInfo(target.TenantId, target.TenantId)
        {
            ConnectionString = target.ConnectionString
        };
        return TenantContextLease<AppTenantInfo>.Enter(accessor, setter, tenant);
    }
}
