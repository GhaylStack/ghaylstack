using System.Data;
using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace GhaylStack.Modules.Multitenancy.Services;

internal static class TenantRenewalLock
{
    private const string PostgreSql = "Npgsql.EntityFrameworkCore.PostgreSQL";
    private const string SqlServer = "Microsoft.EntityFrameworkCore.SqlServer";
    private const string Sqlite = "Microsoft.EntityFrameworkCore.Sqlite";

    internal static IsolationLevel Isolation(DbContext db) => db.Database.ProviderName switch
    {
        PostgreSql or SqlServer => IsolationLevel.ReadCommitted,
        // Microsoft.Data.Sqlite starts a non-deferred write transaction.
        Sqlite => IsolationLevel.Serializable,
        _ => throw new NotSupportedException("Multitenancy.UnsupportedRenewalProvider")
    };

    internal static IQueryable<AppTenantInfo> SelectForUpdate(DbContext db, string id)
    {
        if (db.Database.ProviderName == Sqlite)
        {
            return db.Set<AppTenantInfo>().Where(tenant => tenant.Id == id).AsNoTracking();
        }

        var entity = db.Model.FindEntityType(typeof(AppTenantInfo)) ?? throw InvalidMapping();
        var table = StoreObjectIdentifier.Create(entity, StoreObjectType.Table) ?? throw InvalidMapping();
        var column = entity.FindProperty(nameof(AppTenantInfo.Id))?.GetColumnName(table) ?? throw InvalidMapping();
        var sql = db.GetService<ISqlGenerationHelper>();
        var source = EscapeFormat(sql.DelimitIdentifier(table.Name, table.Schema));
        var key = EscapeFormat(sql.DelimitIdentifier(column));

        // Interpolate only delimited model identifiers. EF binds the tenant ID
        // as a value even when the database collation is case-insensitive.
        var statement = db.Database.ProviderName switch
        {
            PostgreSql => $"SELECT * FROM {source} WHERE {key} = {{0}} FOR UPDATE",
            SqlServer => $"SELECT * FROM {source} WITH (UPDLOCK, HOLDLOCK) WHERE {key} = {{0}}",
            _ => throw new NotSupportedException("Multitenancy.UnsupportedRenewalProvider")
        };
        return db.Set<AppTenantInfo>().FromSqlRaw(statement, id).AsNoTracking();
    }

    private static string EscapeFormat(string identifier)
        => identifier.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);

    private static InvalidOperationException InvalidMapping() => new("Multitenancy.InvalidTenantMapping");
}
