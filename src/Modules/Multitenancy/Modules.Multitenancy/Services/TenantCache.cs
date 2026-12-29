using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Stores;
using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Modules.Multitenancy.Services;

internal static class TenantCache
{
    public static DistributedCacheStore<AppTenantInfo>? Find(IServiceProvider? services)
        => services?.GetService<IEnumerable<IMultiTenantStore<AppTenantInfo>>>()
            ?.OfType<DistributedCacheStore<AppTenantInfo>>().FirstOrDefault();

    public static async Task RefreshAsync(DistributedCacheStore<AppTenantInfo>? cache, AppTenantInfo tenant)
    {
        if (cache is null)
        {
            return;
        }

        // Finbuckle distinguishes adding a missing entry from updating one.
        // A concurrent cache fill can win the race between the two calls.
        if (!await cache.UpdateAsync(tenant).ConfigureAwait(false) &&
            !await cache.AddAsync(tenant).ConfigureAwait(false) &&
            !await cache.UpdateAsync(tenant).ConfigureAwait(false))
        {
            await cache.RemoveAsync(tenant.Id).ConfigureAwait(false);
        }
    }
}
