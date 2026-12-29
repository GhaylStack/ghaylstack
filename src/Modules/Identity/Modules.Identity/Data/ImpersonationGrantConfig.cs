using GhaylStack.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Identity.Data;

public class ImpersonationGrantConfig : IEntityTypeConfiguration<ImpersonationGrant>
{
    public void Configure(EntityTypeBuilder<ImpersonationGrant> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ImpersonationGrants", "identity");
        builder.HasKey(row => row.Id);

        builder.Property(row => row.Jti).HasMaxLength(64).IsRequired();
        builder.Property(row => row.ActorUserId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.ActorUserName).HasMaxLength(256);
        builder.Property(row => row.ActorTenantId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.ImpersonatedUserId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.ImpersonatedUserName).HasMaxLength(256);
        builder.Property(row => row.ImpersonatedTenantId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.Reason).HasMaxLength(500).IsRequired();
        builder.Property(row => row.RevokeReason).HasMaxLength(500);
        builder.Property(row => row.RevokedByUserId).HasMaxLength(64);
        builder.Property(row => row.RevokedByUserName).HasMaxLength(256);
        builder.Property(row => row.ClientId).HasMaxLength(128);
        builder.Property(row => row.IpAddress).HasMaxLength(64);
        builder.Property(row => row.UserAgent).HasMaxLength(512);

        builder.HasIndex(row => row.Jti)
            .IsUnique();
        builder.HasIndex(row => new { row.ImpersonatedTenantId, row.StartedAtUtc })
            .HasDatabaseName("IX_ImpersonationGrants_ImpersonatedTenantId_StartedAtUtc");
        builder.HasIndex(row => new { row.ActorUserId, row.StartedAtUtc })
            .HasDatabaseName("IX_ImpersonationGrants_ActorUserId_StartedAtUtc");
    }
}
