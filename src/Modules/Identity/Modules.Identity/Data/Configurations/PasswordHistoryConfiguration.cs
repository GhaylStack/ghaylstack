using GhaylStack.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Identity.Data.Configurations;

public class PasswordHistoryConfiguration : IEntityTypeConfiguration<PasswordHistory>
{
    public void Configure(EntityTypeBuilder<PasswordHistory> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable(nameof(PasswordHistory), IdentityModuleConstants.SchemaName);
        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.UserId).HasMaxLength(256).IsRequired();
        builder.Property(entry => entry.PasswordHash).IsRequired();
        builder.Property(entry => entry.CreatedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        builder.HasOne(entry => entry.User)
            .WithMany(user => user.PasswordHistories)
            .HasForeignKey(entry => entry.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(entry => entry.UserId);
        builder.HasIndex(entry => new { entry.UserId, entry.CreatedAt });
    }
}
