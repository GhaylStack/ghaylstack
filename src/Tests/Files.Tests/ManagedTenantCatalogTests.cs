using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Extensions;
using Finbuckle.MultiTenant.Stores;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Files.Services.Delivery;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace Files.Tests;

public sealed class ManagedTenantCatalogTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CacheOrderNeverSelectsTheStoreThatCanRetainAStalePositive(bool cacheFirst)
    {
        var services = new ServiceCollection();
        services.AddLogging().AddDistributedMemoryCache();
        var builder = services.AddMultiTenant<AppTenantInfo>();
        var authoritative = Substitute.For<IMultiTenantStore<AppTenantInfo>>();
        var current = new AppTenantInfo("tenant-one", "tenant-one") { IsActive = false };
        authoritative.GetAsync("tenant-one").Returns(current);
        if (cacheFirst)
        {
            builder.WithDistributedCacheStore(TimeSpan.FromMinutes(60));
        }

        services.AddSingleton(authoritative);
        if (!cacheFirst)
        {
            builder.WithDistributedCacheStore(TimeSpan.FromMinutes(60));
        }

        await using var root = services.BuildServiceProvider(validateScopes: true);
        await using var scope = root.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var cache = Assert.Single(provider.GetServices<IMultiTenantStore<AppTenantInfo>>()
            .OfType<DistributedCacheStore<AppTenantInfo>>());
        var stale = new AppTenantInfo("tenant-one", "tenant-one") { IsActive = true };
        Assert.True(await cache.AddAsync(stale));
        Assert.True((await cache.GetAsync("tenant-one"))?.IsActive);
        var store = ManagedTenantCatalog.Resolve(provider);
        Assert.Same(authoritative, store);
        Assert.False((await store.GetAsync("tenant-one"))?.IsActive);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task AbsenceOrAmbiguityCannotGrantAccess(int authorities)
    {
        var services = new ServiceCollection();
        services.AddLogging().AddDistributedMemoryCache();
        services.AddMultiTenant<AppTenantInfo>().WithDistributedCacheStore(TimeSpan.FromMinutes(60));
        for (var i = 0; i < authorities; i++)
        {
            services.AddSingleton(Substitute.For<IMultiTenantStore<AppTenantInfo>>());
        }

        await using var root = services.BuildServiceProvider(validateScopes: true);
        await using var scope = root.CreateAsyncScope();
        Assert.Throws<InvalidOperationException>(() => ManagedTenantCatalog.Resolve(scope.ServiceProvider));
    }
}
