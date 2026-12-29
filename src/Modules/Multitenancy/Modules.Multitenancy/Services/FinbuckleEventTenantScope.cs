using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Stores;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Multitenancy.Services;

public sealed partial class FinbuckleEventTenantScope(
    IMultiTenantContextAccessor<AppTenantInfo> accessor,
    IMultiTenantContextSetter setter,
    IServiceScopeFactory scopeFactory,
    ILogger<FinbuckleEventTenantScope> logger) : IEventTenantScope
{
    public IDisposable Begin(string? tenantId)
    {
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            return TenantContextLease<AppTenantInfo>.Unchanged;
        }

        return TenantContextLease<AppTenantInfo>.Enter(accessor, setter, new AppTenantInfo(tenantId, tenantId));
    }

    public async Task ExecuteAsync(string? tenantId, Func<CancellationToken, Task> action, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(tenantId) || IsCurrentDedicatedTenant(tenantId))
        {
            await action(ct).ConfigureAwait(false);
            return;
        }

        // Finish the catalog lookup before the consumer scope constructs any
        // DbContext. A drain may be running under another tenant on this DB.
        var destination = await ResolveAsync(tenantId, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        using var lease = TenantContextLease<AppTenantInfo>.Enter(accessor, setter, destination);
        await action(ct).ConfigureAwait(false);
    }

    private bool IsCurrentDedicatedTenant(string id)
    {
        var current = accessor.MultiTenantContext.TenantInfo;
        return current is not null && string.Equals(current.Id, id, StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(current.ConnectionString);
    }

    private async Task<AppTenantInfo> ResolveAsync(string id, CancellationToken ct)
    {
        var scope = scopeFactory.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var stores = scope.ServiceProvider.GetServices<IMultiTenantStore<AppTenantInfo>>();
        foreach (var store in stores)
        {
            ct.ThrowIfCancellationRequested();
            var tenant = await store.GetAsync(id).ConfigureAwait(false);
            if (tenant is null)
            {
                continue;
            }

            if (!string.Equals(tenant.Id, id, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The event tenant does not match its catalog record.");
            }

            if (tenant.IsActive)
            {
                return tenant;
            }

            if (store is not DistributedCacheStore<AppTenantInfo>)
            {
                break;
            }
        }

        IdentityOnly(logger, id);
        // Never inherit the worker's connection or substitute a different ID.
        return new AppTenantInfo(id, id) { IsActive = false };
    }

    [LoggerMessage(12001, LogLevel.Warning,
        "Event tenant {TenantId} is missing or inactive. Retaining only the event identity.")]
    private static partial void IdentityOnly(ILogger logger, string tenantId);
}
