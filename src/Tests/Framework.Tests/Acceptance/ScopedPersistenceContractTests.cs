using System.Data;
using System.Data.Common;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing.Persistence;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Persistence.Inteceptors;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace GhaylStack.Framework.Tests.Acceptance;

public sealed class ScopedPersistenceContractTests
{
    private const string PostgresTarget = "Host=localhost;Database=Ledger";
    private const string SqlTarget = "Server=localhost;Initial Catalog=Ledger";
    private const string AssemblyName = "Synthetic.Migrations";

    [Fact]
    public void Registration_guards_run_before_mutating_the_collection()
    {
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>("services", () => PersistenceExtensions.AddGhaylDatabaseOptions(null!, null!));
        Assert.Throws<ArgumentNullException>("configuration", () => services.AddGhaylDatabaseOptions(null!));
        Assert.Throws<ArgumentNullException>("services", () => PersistenceExtensions.AddGhaylDbContext<DbContext>(null!));
        Assert.Empty(services);
    }

    [Fact]
    public void Repeated_binding_preserves_existing_owners_and_registers_each_default_interceptor_once()
    {
        using var configuration = new ConfigurationManager { ["DatabaseOptions:ConnectionString"] = PostgresTarget };
        var services = new ServiceCollection().AddLogging();
        var owner = ServiceDescriptor.Scoped<IScopedDbConnectionProvider>(static _ => new ScopedDbConnectionProvider());
        var registry = ServiceDescriptor.Scoped<AmbientDbTransactionRegistry>(static _ => new AmbientDbTransactionRegistry());
        services.Add(owner);
        services.Add(registry);
        Assert.Same(services, services.AddGhaylDatabaseOptions(configuration));
        Assert.Same(services, services.AddGhaylDatabaseOptions(configuration));

        Assert.Same(owner, Assert.Single(services, entry => entry.ServiceType == owner.ServiceType));
        Assert.Same(registry, Assert.Single(services, entry => entry.ServiceType == registry.ServiceType));

        Assert.Collection(services.Where(entry => entry.ServiceType == typeof(ISaveChangesInterceptor)),
            entry => AssertScoped(entry, typeof(AuditableEntitySaveChangesInterceptor)),
            entry => AssertScoped(entry, typeof(DomainEventsInterceptor)));
        using var root = services.BuildServiceProvider(validateScopes: true);
        Assert.IsType<DatabaseOptionsStartupLogger>(Assert.Single(root.GetServices<IHostedService>()));
        Assert.Same(TimeProvider.System, root.GetRequiredService<TimeProvider>());
        var settings = root.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        Assert.Equal(DbProviders.PostgreSQL, settings.Provider);
        Assert.Equal(PostgresTarget, settings.ConnectionString);
        Assert.Empty(settings.MigrationsAssembly);

        static void AssertScoped(ServiceDescriptor entry, Type implementation)
        {
            Assert.Equal(ServiceLifetime.Scoped, entry.Lifetime);
            Assert.Equal(implementation, entry.ImplementationType);
        }
    }

    [Fact]
    public async Task Missing_connection_and_blank_provider_are_reported_together_at_startup()
    {
        using var configuration = new ConfigurationManager { ["DatabaseOptions:Provider"] = " " };
        using var root = new ServiceCollection().AddGhaylDatabaseOptions(configuration).BuildServiceProvider();
        var startup = root.GetRequiredService<IAsyncStartupValidator>();
        var failure = await Assert.ThrowsAsync<OptionsValidationException>(async () =>
            await startup.ValidateAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));

        Assert.Collection(failure.Failures,
            reason => Assert.Contains(nameof(DatabaseOptions.ConnectionString), reason, StringComparison.Ordinal),
            reason => Assert.Equal("Database provider is required.", reason));
    }

    [Theory]
    [InlineData(" PostgreSQL", PostgresTarget, false)]
    [InlineData("mssql", " ", true)]
    public async Task Unsupported_vendor_and_whitespace_target_fail_only_when_EF_resolves_options(
        string provider, string target, bool blankTarget)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration["DatabaseOptions:Provider"] = provider;
        builder.Configuration["DatabaseOptions:ConnectionString"] = target;
        builder.Services.AddGhaylDatabaseOptions(builder.Configuration);
        Assert.Same(builder.Services, builder.Services.AddGhaylDbContext<DbContext>());
        using var host = builder.Build();
        await host.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.Current.CancellationToken);
        using var scope = host.Services.CreateScope();
        var services = scope.ServiceProvider;
        if (blankTarget)
        {
            Assert.Throws<ArgumentException>("connectionString", () => services.GetRequiredService<DbContextOptions<DbContext>>());
        }
        else
        {
            var failure = Assert.Throws<InvalidOperationException>(() => services.GetRequiredService<DbContextOptions<DbContext>>());
            Assert.Equal("Unsupported database provider.", failure.Message);
        }
    }

    [Theory]
    [InlineData("pOsTgReSqL", PostgresTarget, true, false)]
    [InlineData("mSsQl", SqlTarget, false, true)]
    public void Two_context_types_share_a_borrowed_connection_and_order_interceptors_by_identity(
        string provider, string target, bool development, bool retries)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = development ? Environments.Development : Environments.Production
        });
        var services = builder.Services;
        var tenant = new AppTenantInfo("ledger", "ledger") { ConnectionString = " " };
        services.AddSingleton<IMultiTenantContextAccessor<AppTenantInfo>>(new StaticMultiTenantContextAccessor<AppTenantInfo>(tenant));
        services.AddSingleton(Options.Create(new DatabaseOptions
        {
            Provider = provider,
            ConnectionString = target,
            MigrationsAssembly = AssemblyName
        }));
        services.AddScoped<IScopedDbConnectionProvider, ScopedDbConnectionProvider>();
        services.AddScoped<AmbientDbTransactionRegistry>();

        // Equal records remain separate listeners. Only repeated references collapse.
        var first = new Listener();
        var second = new Listener();
        var last = new Listener();
        services.AddSingleton<ISaveChangesInterceptor>(first);
        services.AddSingleton<ISaveChangesInterceptor>(second);
        services.AddSingleton<IDbTransactionInterceptor>(first);
        services.AddScoped<IDbTransactionInterceptor>(providerScope => providerScope.GetRequiredService<AmbientDbTransactionRegistry>());
        services.AddSingleton<IDbTransactionInterceptor>(last);
        services.AddGhaylDbContext<LedgerContext>();
        services.AddGhaylDbContext<EventingDbContext>();

        using var host = builder.Build();
        using var request = host.Services.CreateScope();
        var scope = request.ServiceProvider;
        var ledger = scope.GetRequiredService<LedgerContext>();
        var events = scope.GetRequiredService<EventingDbContext>();
        var expected = scope.GetRequiredService<IScopedDbConnectionProvider>().GetConnection(provider, target);
        Assert.Same(ledger, scope.GetRequiredService<LedgerContext>());
        Assert.Same(expected, ledger.Database.GetDbConnection());
        Assert.Same(expected, events.Database.GetDbConnection());
        Assert.Equal(ConnectionState.Closed, expected.State);
        Assert.Equal(retries, ledger.Database.CreateExecutionStrategy().RetriesOnFailure);

        var options = scope.GetRequiredService<DbContextOptions<LedgerContext>>();
        var relational = RelationalOptionsExtension.Extract(options);
        Assert.False(relational.IsConnectionOwned);
        Assert.Equal(AssemblyName, relational.MigrationsAssembly);
        var core = options.FindExtension<CoreOptionsExtension>()!;
        Assert.Equal(development, core.IsSensitiveDataLoggingEnabled);
        var registry = scope.GetRequiredService<AmbientDbTransactionRegistry>();
        Assert.Collection(core.Interceptors!,
            item => Assert.Same(first, item),
            item => Assert.Same(second, item),
            item => Assert.Same(registry, item),
            item => Assert.Same(last, item));
    }

    [Fact]
    public void Concurrent_requests_share_only_the_same_vendor_and_literal_target()
    {
        using var pool = new ScopedDbConnectionProvider();
        const string target = "Server=localhost;Database=Ledger";
        var leases = new DbConnection[32];
        var options = new ParallelOptions { CancellationToken = TestContext.Current.CancellationToken };
        Parallel.For(0, leases.Length, options, index =>
        {
            leases[index] = pool.GetConnection(index % 2 == 0 ? "POSTGRESQL" : "postgresql", target);
        });

        var postgres = Assert.IsType<NpgsqlConnection>(leases[0]);
        Assert.All(leases, connection => Assert.Same(postgres, connection));
        Assert.NotSame(postgres, pool.GetConnection("postgresql", target + ";"));
        var sql = Assert.IsType<SqlConnection>(pool.GetConnection("MSSQL", target));
        Assert.NotSame(sql, pool.GetConnection("mssql", "Server=localhost;Database=ledger"));
        Assert.Equal(ConnectionState.Closed, sql.State);
        Assert.Equal(ConnectionState.Closed, postgres.State);
    }

    [Fact]
    public void Disposed_scope_still_checks_arguments_before_state_and_state_before_vendor()
    {
        using var configuration = new ConfigurationManager { ["DatabaseOptions:ConnectionString"] = PostgresTarget };
        using var root = new ServiceCollection().AddGhaylDatabaseOptions(configuration).BuildServiceProvider(validateScopes: true);
        using var active = root.CreateScope();
        var live = active.ServiceProvider.GetRequiredService<IScopedDbConnectionProvider>();
        var connection = live.GetConnection("postgresql", PostgresTarget);
        IScopedDbConnectionProvider retired;
        using (var scope = root.CreateScope())
        {
            retired = scope.ServiceProvider.GetRequiredService<IScopedDbConnectionProvider>();
            Assert.NotSame(connection, retired.GetConnection("postgresql", PostgresTarget));
            Assert.NotSame(active.ServiceProvider.GetRequiredService<AmbientDbTransactionRegistry>(),
                scope.ServiceProvider.GetRequiredService<AmbientDbTransactionRegistry>());
        }

        Assert.Throws<ArgumentNullException>("dbProvider", () => retired.GetConnection(null!, null!));
        Assert.Throws<ArgumentException>("dbProvider", () => retired.GetConnection(" ", null!));
        Assert.Throws<ArgumentNullException>("connectionString", () => retired.GetConnection("unknown", null!));
        Assert.Throws<ArgumentException>("connectionString", () => retired.GetConnection("unknown", "\t"));
        Assert.Throws<ObjectDisposedException>(() => retired.GetConnection("unknown", PostgresTarget));
        Assert.Throws<ObjectDisposedException>(() => retired.GetConnection("postgresql", PostgresTarget));
        Assert.Same(connection, live.GetConnection("PostgreSQL", PostgresTarget));
    }

    private sealed record Listener : ISaveChangesInterceptor, IDbTransactionInterceptor;

    private sealed class LedgerContext(DbContextOptions<LedgerContext> options) : DbContext(options);
}
