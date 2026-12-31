using System;
using System.Data;
using System.Linq.Expressions;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using GhaylStack.Framework.Persistence.Context;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Auditing.Persistence;

/// <summary>Tenant-scoped storage for audit events.</summary>
public sealed class AuditDbContext(
    IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
    DbContextOptions<AuditDbContext> options,
    IOptions<DatabaseOptions> settings,
    IHostEnvironment environment)
    : BaseDbContext(multiTenantContextAccessor, options, settings, environment)
{
    /// <summary>Audit events visible to the current tenant.</summary>
    public DbSet<AuditRecord> AuditRecords => Set<AuditRecord>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasPostgresExtension("pg_trgm");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AuditDbContext).Assembly);
        modelBuilder.Entity<AuditRecord>().IsMultiTenant();
        MapPayloadSearch(modelBuilder);

        // Let the base context apply its filters to the configured entities.
        base.OnModelCreating(modelBuilder);
    }

    private static void MapPayloadSearch(ModelBuilder modelBuilder)
    {
        // The operand and result share a CLR type, but ILIKE requires SQL text.
        var text = new StringTypeMapping("text", DbType.String);
        modelBuilder.HasDbFunction(() => AuditJsonbFunctions.AsText(string.Empty))
            .HasTranslation(arguments =>
                new SqlUnaryExpression(ExpressionType.Convert, arguments[0], typeof(string), text));
    }
}
