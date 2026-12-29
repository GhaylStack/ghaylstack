using System.Data.Common;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace GhaylStack.Framework.Persistence;

public static class OptionsBuilderExtensions
{
    public static DbContextOptionsBuilder ConfigureGhaylDatabase(
        this DbContextOptionsBuilder builder, string dbProvider, string connectionString,
        string migrationsAssembly, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return Configure(builder, dbProvider, migrationsAssembly, isDevelopment,
            configure => builder.UseNpgsql(connectionString, configure),
            configure => builder.UseSqlServer(connectionString, configure));
    }

    public static DbContextOptionsBuilder ConfigureGhaylDatabase(
        this DbContextOptionsBuilder builder, string dbProvider, DbConnection connection,
        string migrationsAssembly, bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(connection);
        return Configure(builder, dbProvider, migrationsAssembly, isDevelopment,
            configure => builder.UseNpgsql(connection, contextOwnsConnection: false, configure),
            configure => builder.UseSqlServer(connection, contextOwnsConnection: false, configure));
    }

    public static DbContextOptionsBuilder ConfigureHeroDatabase(
        this DbContextOptionsBuilder builder, string dbProvider, string connectionString,
        string migrationsAssembly, bool isDevelopment)
        => builder.ConfigureGhaylDatabase(dbProvider, connectionString, migrationsAssembly, isDevelopment);

    public static DbContextOptionsBuilder ConfigureHeroDatabase(
        this DbContextOptionsBuilder builder, string dbProvider, DbConnection connection,
        string migrationsAssembly, bool isDevelopment)
        => builder.ConfigureGhaylDatabase(dbProvider, connection, migrationsAssembly, isDevelopment);

    private static DbContextOptionsBuilder Configure(
        DbContextOptionsBuilder builder, string dbProvider, string migrationsAssembly, bool isDevelopment,
        Action<Action<NpgsqlDbContextOptionsBuilder>> postgres,
        Action<Action<SqlServerDbContextOptionsBuilder>> sqlServer)
    {
        if (string.Equals(dbProvider, DbProviders.PostgreSQL, StringComparison.OrdinalIgnoreCase))
        {
            postgres(options => options.MigrationsAssembly(migrationsAssembly));
        }
        else if (string.Equals(dbProvider, DbProviders.MSSQL, StringComparison.OrdinalIgnoreCase))
        {
            sqlServer(options => options.MigrationsAssembly(migrationsAssembly).EnableRetryOnFailure());
        }
        else
        {
            throw new InvalidOperationException("Unsupported database provider.");
        }

        return builder
            .EnableDetailedErrors(isDevelopment)
            .EnableSensitiveDataLogging(isDevelopment)
            .ConfigureWarnings(warnings => warnings.Log(RelationalEventId.PendingModelChangesWarning));
    }
}
