using GhaylStack.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Identity.Data.Configurations;

public class UserSessionConfiguration : IEntityTypeConfiguration<UserSession>
{
    public void Configure(EntityTypeBuilder<UserSession> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("UserSessions", "identity");
        builder.HasKey(row => row.Id);

        builder.Property(row => row.UserId).HasMaxLength(450).IsRequired();
        builder.Property(row => row.RefreshTokenHash).HasMaxLength(256).IsRequired();
        builder.Property(row => row.IpAddress).HasMaxLength(45).IsRequired();
        builder.Property(row => row.UserAgent).HasMaxLength(1024).IsRequired();
        builder.Property(row => row.DeviceType).HasMaxLength(50);
        builder.Property(row => row.Browser).HasMaxLength(100);
        builder.Property(row => row.BrowserVersion).HasMaxLength(50);
        builder.Property(row => row.OperatingSystem).HasMaxLength(100);
        builder.Property(row => row.OsVersion).HasMaxLength(50);
        builder.Property(row => row.RevokedBy).HasMaxLength(450);
        builder.Property(row => row.RevokedReason).HasMaxLength(500);
        builder.Property(row => row.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        builder.HasOne(row => row.User)
            .WithMany()
            .HasForeignKey(row => row.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(row => row.UserId);
        builder.HasIndex(row => row.RefreshTokenHash);
        builder.HasIndex(row => row.ExpiresAt);
        builder.HasIndex(row => new { row.UserId, row.IsRevoked });
    }
}
