using System.Data;
using GhaylStack.Modules.Multitenancy.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Multitenancy.Tests.Acceptance;

// The design tools read the working directory and process environment.
[CollectionDefinition(DisableParallelization = true)]
internal sealed class CatalogToolingScope;

[Collection<CatalogToolingScope>]
public sealed class DesignTimeCatalogTests
{
    private const string Provider = "DatabaseOptions__Provider";
    private const string Connection = "DatabaseOptions__ConnectionString";
    private const string Migrations = "DatabaseOptions__MigrationsAssembly";
    private const string Development = "appsettings.Development.json";
    private const string Standard = "appsettings.json";
    private const string DefaultMigrations = "GhaylStack.Migrations.PostgreSQL";
    private const string BaseSettings = """
        {"DatabaseOptions":{"ConnectionString":"Host=localhost;Database=catalog_base"}}
        """;
    private const string OverrideSettings = """
        {"DatabaseOptions":{"ConnectionString":"Host=localhost;Database=catalog_dev","MigrationsAssembly":"Catalog.Tools"}}
        """;

    [Theory]
    [InlineData(false, "catalog_base", DefaultMigrations)]
    [InlineData(true, "catalog_dev", "Catalog.Tools")]
    public void Files_select_the_offline_provider_and_migration_source(bool development, string database, string assembly)
    {
        InCleanDirectory(() =>
        {
            File.WriteAllText(Standard, BaseSettings);
            if (development)
            {
                File.WriteAllText(Development, OverrideSettings);
            }

            AssertSelection(database, assembly);
        });
    }

    [Theory]
    [InlineData("   ", DefaultMigrations)]
    [InlineData("Custom.Catalog", "Custom.Catalog")]
    public void Environment_takes_priority_over_both_files(string requested, string chosen)
    {
        InCleanDirectory(() =>
        {
            File.WriteAllText(Standard, BaseSettings);
            File.WriteAllText(Development, OverrideSettings);
            Environment.SetEnvironmentVariable(Provider, "postgreSQL");
            Environment.SetEnvironmentVariable(Connection, "Host=localhost;Database=catalog_env");
            Environment.SetEnvironmentVariable(Migrations, requested);

            AssertSelection("catalog_env", chosen);
        });
    }

    [Fact]
    public void Provider_refusal_precedes_connection_validation()
    {
        InCleanDirectory(() =>
        {
            Environment.SetEnvironmentVariable(Provider, "MSSQL");
            var refused = Assert.Throws<NotSupportedException>(Create);
            Assert.Equal("Tenant catalog tooling requires PostgreSQL.", refused.Message);
            Assert.Null(refused.InnerException);
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void Absent_connection_never_uses_an_implicit_database(string? value)
    {
        InCleanDirectory(() =>
        {
            Environment.SetEnvironmentVariable(Connection, value);
            AssertSafeRefusal("Set DatabaseOptions:ConnectionString for design-time catalog access.");
        });
    }

    [Theory]
    [InlineData("Host=localhost;Port=not-a-number;Password=DO_NOT_ECHO")]
    [InlineData("Host=localhost;UnknownSetting=DO_NOT_ECHO")]
    public void A_malformed_connection_does_not_disclose_the_input(string value)
    {
        InCleanDirectory(() =>
        {
            Environment.SetEnvironmentVariable(Connection, value);
            AssertSafeRefusal("The design-time PostgreSQL connection configuration is invalid.");
        });
    }

    [Theory]
    [InlineData(Standard)]
    [InlineData(Development)]
    public void Broken_settings_cannot_be_ignored_or_expose_json_text(string file)
    {
        InCleanDirectory(() =>
        {
            File.WriteAllText(file, """{"DO_NOT_ECHO":invalid}""");
            Environment.SetEnvironmentVariable(Connection, "Host=localhost;Database=catalog_env");
            AssertSafeRefusal("Unable to read the design-time database settings.");
        });
    }

    private static TenantDbContext Create() => new TenantDbContextFactory().CreateDbContext([]);

    private static void AssertSafeRefusal(string message)
    {
        var refused = Assert.Throws<InvalidOperationException>(Create);
        Assert.Equal(message, refused.Message);
        Assert.Null(refused.InnerException);
        Assert.DoesNotContain("DO_NOT_ECHO", refused.ToString(), StringComparison.Ordinal);
    }

    private static void AssertSelection(string database, string assembly)
    {
        using var context = Create();
        Assert.Equal("Npgsql.EntityFrameworkCore.PostgreSQL", context.Database.ProviderName);
        var options = context.GetService<IDbContextOptions>();
        var relational = Assert.Single(options.Extensions.OfType<RelationalOptionsExtension>());
        Assert.Equal(assembly, relational.MigrationsAssembly);
        var connection = context.Database.GetDbConnection();
        Assert.Equal(ConnectionState.Closed, connection.State);
        Assert.Equal(database, connection.Database);
    }

    private static bool CatalogSetting(string name)
    {
        var normalized = name.Replace(":", "__", StringComparison.Ordinal);
        return normalized.Equals(Provider, StringComparison.OrdinalIgnoreCase)
            || normalized.Equals(Connection, StringComparison.OrdinalIgnoreCase)
            || normalized.Equals(Migrations, StringComparison.OrdinalIgnoreCase);
    }

    private static void InCleanDirectory(Action check)
    {
        var original = Directory.GetCurrentDirectory();
        var settings = Environment.GetEnvironmentVariables().Keys.Cast<string>()
            .Where(CatalogSetting)
            .ToDictionary(name => name, name => Environment.GetEnvironmentVariable(name), StringComparer.Ordinal);
        var folder = Directory.CreateTempSubdirectory("catalog-options-");
        try
        {
            Directory.SetCurrentDirectory(folder.FullName);
            foreach (var name in settings.Keys)
            {
                Environment.SetEnvironmentVariable(name, null);
            }
            check();
        }
        finally
        {
            Directory.SetCurrentDirectory(original);
            Environment.SetEnvironmentVariable(Provider, null);
            Environment.SetEnvironmentVariable(Connection, null);
            Environment.SetEnvironmentVariable(Migrations, null);
            foreach (var (name, value) in settings)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
            File.Delete(Path.Combine(folder.FullName, Standard));
            File.Delete(Path.Combine(folder.FullName, Development));
            folder.Delete();
        }
    }
}
