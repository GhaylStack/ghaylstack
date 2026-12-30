using GhaylStack.Framework.Shared.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace GhaylStack.Modules.Multitenancy.Data;

public sealed class TenantDbContextFactory : IDesignTimeDbContextFactory<TenantDbContext>
{
    private const string DefaultAssembly = "GhaylStack.Migrations.PostgreSQL";

    public TenantDbContext CreateDbContext(string[] args)
    {
        using var configuration = new ConfigurationManager();
        LoadSettings(configuration);
        var database = configuration.GetSection(nameof(DatabaseOptions));

        var provider = database[nameof(DatabaseOptions.Provider)] ?? DbProviders.PostgreSQL;
        if (!string.Equals(provider, DbProviders.PostgreSQL, StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException("Tenant catalog tooling requires PostgreSQL.");
        }

        var assembly = database[nameof(DatabaseOptions.MigrationsAssembly)];
        var connection = RequireConnection(database[nameof(DatabaseOptions.ConnectionString)]);
        var options = new DbContextOptionsBuilder<TenantDbContext>();
        options.UseNpgsql(connection, postgres =>
            postgres.MigrationsAssembly(string.IsNullOrWhiteSpace(assembly) ? DefaultAssembly : assembly));
        return new TenantDbContext(options.Options);
    }

    private static void LoadSettings(ConfigurationManager configuration)
    {
        try
        {
            configuration.SetBasePath(Directory.GetCurrentDirectory())
                .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
                .AddJsonFile("appsettings.Development.json", optional: true, reloadOnChange: false)
                .AddEnvironmentVariables();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or FormatException or UnauthorizedAccessException)
        {
            // Parsing errors can include lines from a file containing credentials.
            throw new InvalidOperationException("Unable to read the design-time database settings.");
        }
    }

    private static string RequireConnection(string? connection)
    {
        if (string.IsNullOrWhiteSpace(connection))
        {
            throw new InvalidOperationException("Set DatabaseOptions:ConnectionString for design-time catalog access.");
        }

        // Authentication is supplied by the explicit configuration or the PostgreSQL provider.
        try
        {
            _ = new NpgsqlConnectionStringBuilder(connection);
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException or InvalidCastException)
        {
            throw new InvalidOperationException("The design-time PostgreSQL connection configuration is invalid.");
        }

        return connection;
    }
}
