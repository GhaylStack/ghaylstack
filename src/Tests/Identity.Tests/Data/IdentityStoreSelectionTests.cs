using System.Data;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Extensions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Identity.Tests.Data;

public sealed class IdentityStoreSelectionTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ScopedRegistrationSelectsThePhysicalDatabaseForEachTenantAndRestoresTheCaller(
        bool dedicatedHome, bool dedicatedTarget)
    {
        var ct = TestContext.Current.CancellationToken;
        var settings = new DatabaseOptions
        {
            ConnectionString = "Host=localhost;Database=shared",
            MigrationsAssembly = "Synthetic.Migrations"
        };
        var services = new ServiceCollection().AddLogging()
            .AddSingleton(Options.Create(settings))
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddScoped<IScopedDbConnectionProvider, ScopedDbConnectionProvider>()
            .AddScoped<AmbientDbTransactionRegistry>()
            .AddGhaylDbContext<IdentityDbContext>();
        services.AddMultiTenant<AppTenantInfo>().WithInMemoryStore();
        await using var root = services.BuildServiceProvider(validateScopes: true);
        await using var request = root.CreateAsyncScope();
        var provider = request.ServiceProvider;
        var home = Tenant("home", dedicatedHome);
        var target = Tenant("target", dedicatedTarget);
        var catalog = provider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
        Assert.True(await catalog.AddAsync(home));
        Assert.True(await catalog.AddAsync(target));

        var setter = provider.GetRequiredService<IMultiTenantContextSetter>();
        var accessor = provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(home);
        var original = accessor.MultiTenantContext;
        var acting = provider.GetRequiredService<IdentityDbContext>();
        var connection = acting.Database.GetDbConnection();
        Assert.Equal(dedicatedHome ? "home" : "shared", connection.Database);
        Assert.Equal(ConnectionState.Closed, connection.State);

        // Inspect EF's actual Npgsql connection selection without opening a socket.
        var resolved = await BoundSession.InTenantAsync(provider, target.Id, scope =>
        {
            Assert.Equal(target.Id, accessor.MultiTenantContext.TenantInfo?.Id);
            var selected = scope.GetRequiredService<IdentityDbContext>().Database.GetDbConnection();
            Assert.NotSame(connection, selected);
            Assert.Equal(ConnectionState.Closed, selected.State);
            return Task.FromResult(selected.Database);
        }, ct);

        Assert.Equal(dedicatedTarget ? "target" : "shared", resolved);
        Assert.Same(original, accessor.MultiTenantContext);
        Assert.Same(connection, provider.GetRequiredService<IdentityDbContext>().Database.GetDbConnection());
        Assert.Equal(dedicatedHome ? "home" : "shared", connection.Database);
        Assert.Equal(ConnectionState.Closed, connection.State);
    }

    private static AppTenantInfo Tenant(string id, bool dedicated) => new(id, id)
    {
        IsActive = true,
        ConnectionString = dedicated ? $"Host=localhost;Database={id}" : string.Empty
    };
}
