using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Identity.Tests.Support;

// Keep one in-memory database per test. Each caller opens a fresh EF change
// tracker and must respect the tenant filter, including when tenants share a DB.
internal sealed class IdentityAcceptanceStore : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await _connection.OpenAsync(ct);
        await using var db = Open();
        await db.Database.EnsureCreatedAsync(ct);
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();

    internal IdentityDbContext Open(string tenant = "acme") =>
        Open(new StaticMultiTenantContextAccessor<AppTenantInfo>(new(tenant, tenant)));

    internal IdentityDbContext Open(IMultiTenantContextAccessor<AppTenantInfo> selection)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>().UseSqlite(_connection).Options;
        return new IdentityDbContext(selection, options, Options.Create(new DatabaseOptions()), Substitute.For<IHostEnvironment>());
    }
}
