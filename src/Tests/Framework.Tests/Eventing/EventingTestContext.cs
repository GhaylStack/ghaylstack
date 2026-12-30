using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Framework.Tests.Eventing;

internal static class EventingTestContext
{
    public static EventingDbContext CreateSqlite()
    {
        // A private SQLite database lives exactly as long as its open connection.
        var connection = new SqliteConnection("DataSource=:memory:");
        OwnedContext? context = null;
        try
        {
            connection.Open();
            var options = new DbContextOptionsBuilder<EventingDbContext>()
                .UseSqlite(connection)
                .Options;
            context = new OwnedContext(Tenant(), options, Settings(), Host(), connection);
            context.Database.EnsureCreated();
            return context;
        }
        catch
        {
            if (context is null)
                connection.Dispose();
            else
                context.Dispose();

            throw;
        }
    }

    internal static IMultiTenantContextAccessor<AppTenantInfo> Tenant()
    {
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(new AppTenantInfo()));
        return accessor;
    }

    internal static IHostEnvironment Host()
    {
        var host = Substitute.For<IHostEnvironment>();
        host.EnvironmentName.Returns(Environments.Production);
        return host;
    }

    // The two fixtures share application settings. EF selects its provider separately.
    internal static IOptions<DatabaseOptions> Settings() => Options.Create(new DatabaseOptions
    {
        Provider = "postgresql",
        ConnectionString = string.Empty,
        MigrationsAssembly = "GhaylStack.Migrations.PostgreSQL"
    });

    private sealed class OwnedContext(
        IMultiTenantContextAccessor<AppTenantInfo> tenant,
        DbContextOptions<EventingDbContext> options,
        IOptions<DatabaseOptions> settings,
        IHostEnvironment host,
        SqliteConnection connection) : EventingDbContext(tenant, options, settings, host)
    {
        public override void Dispose()
        {
            try
            {
                base.Dispose();
            }
            finally
            {
                connection.Dispose();
            }
        }

        public override async ValueTask DisposeAsync()
        {
            try
            {
                await base.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
