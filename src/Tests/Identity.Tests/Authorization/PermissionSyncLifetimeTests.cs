using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace GhaylStack.Modules.Identity.Tests.Authorization;

public sealed class PermissionSyncLifetimeTests
{
    [Fact]
    public async Task DiscoveryRetriesAndEachFailingTenantGetsItsOwnScope()
    {
        int attempts = 0;
        var visited = new List<ScopeLease>();
        var services = new ServiceCollection();
        services.AddScoped(static _ => new ScopeLease());
        services.AddScoped<IMultiTenantStore<AppTenantInfo>>(provider =>
        {
            if (++attempts == 1)
            {
                throw new InvalidOperationException("The catalog is still initializing.");
            }

            var lease = provider.GetRequiredService<ScopeLease>();
            var store = Substitute.For<IMultiTenantStore<AppTenantInfo>>();
            store.GetAllAsync().Returns(Task.FromResult(EnumerateTenants(lease)));
            return store;
        });

        services.AddScoped(provider =>
        {
            var lease = provider.GetRequiredService<ScopeLease>();
            var setter = Substitute.For<IMultiTenantContextSetter>();
            setter.When(value => value.MultiTenantContext = Arg.Any<IMultiTenantContext>())
                .Do(call => lease.Tenant = call.Arg<IMultiTenantContext>().TenantInfo?.Id);
            return setter;
        });
        services.AddScoped<RolePermissionSyncer>(provider =>
        {
            var lease = provider.GetRequiredService<ScopeLease>();
            visited.Add(lease);
            throw new InvalidOperationException("Synthetic failure while opening the tenant store.");
        });

        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var host = CreateService(provider);
        var token = TestContext.Current.CancellationToken;
        await host.StartAsync(token);
        await host.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(15), token);

        Assert.Equal(2, attempts);
        Assert.Equal(["acme", "globex"], visited.Select(static lease => lease.Tenant));
        Assert.NotSame(visited[0], visited[1]);
        Assert.All(visited, static lease => Assert.True(lease.Disposed));
    }

    [Fact]
    public async Task HostCancellationAlsoInterruptsPendingDiscovery()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var catalog = new TaskCompletionSource<IEnumerable<AppTenantInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = Substitute.For<IMultiTenantStore<AppTenantInfo>>();
        store.GetAllAsync().Returns(_ =>
        {
            started.TrySetResult();
            return catalog.Task;
        });

        using var provider = new ServiceCollection().AddSingleton(store).BuildServiceProvider();
        using var host = CreateService(provider);
        var token = TestContext.Current.CancellationToken;
        await host.StartAsync(token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
        await host.StopAsync(token).WaitAsync(TimeSpan.FromSeconds(10), token);

        Assert.True(host.ExecuteTask!.IsCompleted);
        catalog.TrySetResult([]);
    }

    private static RolePermissionSyncHostedService CreateService(IServiceProvider provider) =>
        new(provider, Options.Create(new PermissionSyncOptions()), NullLogger<RolePermissionSyncHostedService>.Instance);

    private static IEnumerable<AppTenantInfo> EnumerateTenants(ScopeLease lease)
    {
        ObjectDisposedException.ThrowIf(lease.Disposed, lease);
        yield return new AppTenantInfo { Id = "acme", Identifier = "acme" };
        yield return new AppTenantInfo { Id = "globex", Identifier = "globex" };
    }

    private sealed class ScopeLease : IDisposable
    {
        public string? Tenant { get; set; }
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }
}
