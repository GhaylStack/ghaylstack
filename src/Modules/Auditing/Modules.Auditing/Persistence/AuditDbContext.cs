using System;
using System.Collections.Generic;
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
public sealed class AuditDbContext : BaseDbContext
{
    private static readonly StringTypeMapping SearchText = new("text", DbType.String);

    /// <summary>Uses the tenant and database settings supplied by the host or migrator.</summary>
    public AuditDbContext(
        IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
        DbContextOptions<AuditDbContext> options,
        IOptions<DatabaseOptions> settings,
        IHostEnvironment environment)
        : base(multiTenantContextAccessor, options, settings, environment)
    {
    }

    /// <summary>Audit events visible to the current tenant.</summary>
    public DbSet<AuditRecord> AuditRecords => Set<AuditRecord>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        ConfigurePostgresSearch(modelBuilder);
        MapTenantRecords(modelBuilder);

        // Let the base context apply its filters to the configured entities.
        base.OnModelCreating(modelBuilder);
    }

    private static void MapTenantRecords(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AuditRecordConfiguration).Assembly);
        modelBuilder.Entity<AuditRecord>().IsMultiTenant();
    }

    private static void ConfigurePostgresSearch(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("pg_trgm");

        // Bind the exact overload without evaluating the translation-only marker.
        Func<string, string> marker = AuditJsonbFunctions.AsText;
        modelBuilder.HasDbFunction(marker.Method).HasTranslation(CastPayloadToText);
    }

    // ILIKE requires a SQL cast even though both CLR values are strings.
    private static SqlUnaryExpression CastPayloadToText(IReadOnlyList<SqlExpression> arguments) =>
        new(ExpressionType.Convert, arguments[0], SearchText.ClrType, SearchText);
}
