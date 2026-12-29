using GhaylStack.Modules.Multitenancy.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Multitenancy.Data.Configurations;

public sealed class TenantExpiryNoticeConfiguration : IEntityTypeConfiguration<TenantExpiryNotice>
{
    public void Configure(EntityTypeBuilder<TenantExpiryNotice> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("TenantExpiryNotices", "tenant");
        builder.HasKey(row => row.Id);

        builder.Property(row => row.TenantId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.NoticeType).HasMaxLength(32).IsRequired();
        builder.Property(row => row.ValidUptoUtc).IsRequired();
        builder.Property(row => row.CreatedAtUtc).IsRequired();

        builder.HasIndex(row => new { row.TenantId, row.NoticeType, row.ValidUptoUtc })
            .IsUnique()
            .HasDatabaseName("ux_tenant_expiry_notices_tenant_type_validupto");
    }
}
