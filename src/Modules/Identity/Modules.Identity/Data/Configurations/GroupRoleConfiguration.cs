using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Identity.Data.Configurations;

public class GroupRoleConfiguration : IEntityTypeConfiguration<GroupRole>
{
    public void Configure(EntityTypeBuilder<GroupRole> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("GroupRoles", "identity");
        builder.HasKey(row => new { row.GroupId, row.RoleId });
        builder.IsMultiTenant();

        builder.Property(row => row.RoleId).HasMaxLength(450).IsRequired();

        builder.HasOne(row => row.Group)
            .WithMany(group => group.GroupRoles)
            .HasForeignKey(row => row.GroupId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(row => row.Role)
            .WithMany()
            .HasForeignKey(row => row.RoleId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(row => row.GroupId);
        builder.HasIndex(row => row.RoleId);
    }
}
