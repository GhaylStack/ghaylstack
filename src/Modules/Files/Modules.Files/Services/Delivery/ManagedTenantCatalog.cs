using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Stores;
using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Modules.Files.Services.Delivery;

internal static class ManagedTenantCatalog
{
    internal static IMultiTenantStore<AppTenantInfo> Resolve(IServiceProvider services)
    {
        // The host registers a distributed resolution cache in front of the tenant catalog.
        // Fail closed on a missing or ambiguous authority regardless of registration order.
        return services.GetServices<IMultiTenantStore<AppTenantInfo>>()
            .Single(store => store is not DistributedCacheStore<AppTenantInfo>);
    }
}
