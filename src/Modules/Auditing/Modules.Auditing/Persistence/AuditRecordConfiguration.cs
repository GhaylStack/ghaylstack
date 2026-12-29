using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Auditing.Persistence;

public class AuditRecordConfiguration : IEntityTypeConfiguration<AuditRecord>
{
    public void Configure(EntityTypeBuilder<AuditRecord> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("AuditRecords", "audit");
        builder.HasKey(row => row.Id);
        builder.IsMultiTenant();

        builder.Property(row => row.EventType).HasConversion<int>();
        builder.Property(row => row.Severity).HasConversion<byte>();
        builder.Property(row => row.Tags).HasConversion<long>();
        builder.Property(row => row.PayloadJson).HasColumnType("jsonb");

        builder.HasIndex(row => new { row.TenantId, row.OccurredAtUtc })
            .IsDescending(false, true)
            .HasDatabaseName("IX_AuditRecords_Tenant_OccurredAt");
        builder.HasIndex(row => new { row.TenantId, row.EventType, row.OccurredAtUtc })
            .IsDescending(false, false, true)
            .HasDatabaseName("IX_AuditRecords_Tenant_EventType_OccurredAt");
        builder.HasIndex(row => row.CorrelationId).HasDatabaseName("IX_AuditRecords_CorrelationId");
        builder.HasIndex(row => row.TraceId).HasDatabaseName("IX_AuditRecords_TraceId");

        AddSearchIndex(builder.HasIndex(row => row.Source), "IX_AuditRecords_Source_trgm", "gin_trgm_ops");
        AddSearchIndex(builder.HasIndex(row => row.UserName), "IX_AuditRecords_UserName_trgm", "gin_trgm_ops");
        AddSearchIndex(builder.HasIndex(row => row.PayloadJson), "IX_AuditRecords_PayloadJson_gin", "jsonb_path_ops");
    }

    private static void AddSearchIndex(IndexBuilder<AuditRecord> index, string name, string operatorClass)
    {
        index.HasDatabaseName(name)
            .HasAnnotation("Npgsql:IndexMethod", "gin")
            .HasAnnotation("Npgsql:IndexOperators", new[] { operatorClass });
    }
}
