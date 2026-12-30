using System.Reflection;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.PostgresSchema;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

namespace Architecture.Tests;

public sealed class MigrationContractTests
{
    private const string Migrations = "GhaylStack.Migrations.PostgreSQL";

    [Fact]
    public void AllPostgresModelsMatchTheirCommittedSnapshots()
    {
        var contexts = Assembly.Load(Migrations).GetTypes()
            .Where(type => typeof(ModelSnapshot).IsAssignableFrom(type) && !type.IsAbstract)
            .Select(type => type.GetCustomAttribute<DbContextAttribute>()!.ContextType)
            .OrderBy(type => type.Name, StringComparer.Ordinal)
            .ToArray();

        // Missing snapshots and duplicate owners are also drift.
        contexts.Select(type => type.Name).ToArray().ShouldBe(new[]
        {
            "AuditDbContext", "BillingDbContext", "CatalogDbContext", "ChatDbContext",
            "EventingDbContext", "FilesDbContext", "IdentityDbContext", "NotificationsDbContext",
            "OrganizationsDbContext", "TenantDbContext", "TicketsDbContext", "WebhookDbContext",
            "WorkflowsDbContext"
        });

        var pending = new List<string>();
        foreach (var owner in contexts)
        {
            using var context = CreateModel(owner);
            context.Database.GetMigrations().ShouldNotBeEmpty(owner.Name);
            if (context.Database.HasPendingModelChanges())
            {
                pending.Add(owner.Name);
            }
        }

        pending.ShouldBeEmpty("Review the mapping that drifted. Never edit an applied migration to silence this test.");
    }

    [Fact]
    public void UpgradeAndRollbackScriptsGuardEveryOwnerWithoutOpeningAConnection()
    {
        var library = typeof(PostgresScript).Assembly;
        library.GetName().Name.ShouldBe(Migrations);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var resources = library.GetManifestResourceNames().ToHashSet(StringComparer.Ordinal);
        foreach (var type in library.GetTypes().Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(ModelSnapshot))))
        {
            var owner = type.GetCustomAttribute<DbContextAttribute>()!.ContextType;
            using var model = CreateModel(owner);
            var sequence = model.Database.GetMigrations().ToArray();
            resources.Remove($"Schema.{owner.Name}.00.check.sql").ShouldBeTrue();
            for (int step = 1; step <= sequence.Length; step++)
            {
                ids.Add(sequence[step - 1]).ShouldBeTrue();
                foreach (string action in new[] { "up", "down", "check" })
                {
                    resources.Remove(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"Schema.{owner.Name}.{step:D2}.{action}.sql")).ShouldBeTrue();
                }
            }

            foreach (bool reverse in new[] { false, true })
            {
                var script = PostgresScript.Export(model, reverse);
                script.ShouldStartWith("DO $gs_preflight$");
                script.ShouldContain("Unknown or malformed migration history");
                script.ShouldContain("Managed schema does not match the required prefix");
                script.ShouldContain("START TRANSACTION;");
                script.ShouldNotContain("DROP EXTENSION");
                if (owner.Name == "CatalogDbContext" && !reverse)
                {
                    var guard = script.IndexOf("DO $gs_ownership$", StringComparison.Ordinal);
                    guard.ShouldBeGreaterThan(0);
                    guard.ShouldBeLessThan(script.IndexOf("START TRANSACTION;", StringComparison.Ordinal));
                }
            }

            model.Database.GetDbConnection().State.ShouldBe(System.Data.ConnectionState.Closed);
        }
        ids.Count.ShouldBe(59);
        resources.ShouldBeEmpty();
    }

    private static DbContext CreateModel(Type owner)
    {
        var factoryType = typeof(DbContextOptionsBuilder<>).MakeGenericType(owner);
        var factory = (DbContextOptionsBuilder)Activator.CreateInstance(factoryType)!;

        // Both migrations APIs inspect local model metadata. Neither opens a connection.
        factory.UseNpgsql(options => options.MigrationsAssembly(Migrations));
        var constructor = owner.GetConstructors().Single();
        object[] inputs = constructor.GetParameters().Length == 1
            ? [factory.Options]
            : [new TenantScope(), factory.Options, Options.Create(new DatabaseOptions { MigrationsAssembly = Migrations }), new TestHost()];
        return (DbContext)constructor.Invoke(inputs);
    }

    private sealed class TenantScope : IMultiTenantContextAccessor<AppTenantInfo>
    {
        public IMultiTenantContext<AppTenantInfo> MultiTenantContext { get; set; } =
            new MultiTenantContext<AppTenantInfo>(new AppTenantInfo("model", "model") { IsActive = true });

        IMultiTenantContext IMultiTenantContextAccessor.MultiTenantContext => MultiTenantContext;
    }

    private sealed class TestHost : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "ModelContracts";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
