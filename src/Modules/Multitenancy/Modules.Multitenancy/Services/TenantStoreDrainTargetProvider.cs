using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;

namespace GhaylStack.Modules.Multitenancy.Services;

public sealed class TenantStoreDrainTargetProvider(IMultiTenantStore<AppTenantInfo> tenantStore)
    : IEventingDrainTargetProvider
{
    public async Task<IReadOnlyList<EventingDrainTarget>> GetTargetsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var connections = new HashSet<string>(StringComparer.Ordinal);
        var targets = new List<EventingDrainTarget> { new(null, null) };

        foreach (var tenant in await tenantStore.GetAllAsync().ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            var connection = tenant.ConnectionString;
            if (tenant.IsActive && !string.IsNullOrWhiteSpace(connection) && connections.Add(connection))
            {
                targets.Add(new EventingDrainTarget(tenant.Id, connection));
            }
        }

        return targets;
    }
}
