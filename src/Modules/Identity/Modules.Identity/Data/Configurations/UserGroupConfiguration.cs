using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Identity.Data.Configurations;

public class UserGroupConfiguration : IEntityTypeConfiguration<UserGroup>
{
    public void Configure(EntityTypeBuilder<UserGroup> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("UserGroups", "identity");
        builder.HasKey(row => new { row.UserId, row.GroupId });
        builder.IsMultiTenant();

        builder.Property(row => row.UserId).HasMaxLength(450).IsRequired();
        builder.Property(row => row.AddedBy).HasMaxLength(450);
        builder.Property(row => row.AddedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");

        builder.HasOne(row => row.Group)
            .WithMany(group => group.UserGroups)
            .HasForeignKey(row => row.GroupId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(row => row.User)
            .WithMany()
            .HasForeignKey(row => row.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(row => row.UserId);
        builder.HasIndex(row => row.GroupId);
    }
}
