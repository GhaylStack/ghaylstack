using System.Data.Common;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Integration.Tests.Database;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Integration.Tests.Tests.Quota;

public sealed class PostgreSqlUserCountQuotaGaugeProviderTests(PostgresOperatorCluster cluster)
    : IClassFixture<PostgresOperatorCluster>
{
    [Fact]
    public async Task OtherTenantIsCountedByOneParameterizedAggregateOnTheSharedDatabase()
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        budget.CancelAfter(TimeSpan.FromMinutes(2));
        var ct = budget.Token;
        await using var connection = await cluster.OpenDatabaseAsync(ct);
        var builder = Host.CreateEmptyApplicationBuilder(null);
        var settings = Options.Create(new DatabaseOptions());
        var options = new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(connection);
        IdentityDbContext Open(string tenant) => new(
            new StaticMultiTenantContextAccessor<AppTenantInfo>(new(tenant, tenant) { IsActive = true }),
            options.Options, settings, builder.Environment);

        await using (var home = Open("acme"))
        {
            await home.Database.EnsureCreatedAsync(ct);
            home.Users.Add(new GhaylUser { Id = "local", IsActive = true });
            await home.SaveChangesAsync(ct);
        }

        await using (var target = Open("globex"))
        {
            target.Users.AddRange(
                new GhaylUser { Id = "active", IsActive = true },
                new GhaylUser { Id = "disabled", IsActive = false });
            await target.SaveChangesAsync(ct);
        }

        var probe = new QueryProbe();
        options.AddInterceptors(probe);
        builder.Services.AddScoped(_ => Open("acme"));
        builder.Services.AddIdentityCore<GhaylUser>().AddRoles<GhaylRole>().AddEntityFrameworkStores<IdentityDbContext>();
        using var host = builder.Build();
        await using var scope = host.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<GhaylUser>>();
        var gauge = new UserCountQuotaGaugeProvider(users);

        Assert.Equal(2L, await gauge.GetCurrentAsync("globex", ct));
        var read = Assert.Single(probe.Reads);
        Assert.Equal(ct, read.Token);
        Assert.Contains("count(", read.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("TenantId", read.Sql, StringComparison.Ordinal);
        Assert.Equal("globex", Assert.Single(read.Values));
        Assert.DoesNotContain("globex", read.Sql, StringComparison.OrdinalIgnoreCase);

        Assert.Equal(1L, await gauge.GetCurrentAsync("acme", ct));
        Assert.Equal(0L, await gauge.GetCurrentAsync("GLOBEX", ct));
        Assert.Equal("local", await users.Users.Select(user => user.Id).SingleAsync(ct));
    }

    private sealed class QueryProbe : DbCommandInterceptor
    {
        internal List<(string Sql, string[] Values, CancellationToken Token)> Reads { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            var values = command.Parameters.Cast<DbParameter>().Select(p => p.Value).OfType<string>().ToArray();
            Reads.Add((command.CommandText, values, cancellationToken));
            return ValueTask.FromResult(result);
        }
    }
}
