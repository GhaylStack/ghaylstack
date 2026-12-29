using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Identity.Data.Configurations;

public class GroupConfiguration : IEntityTypeConfiguration<Group>
{
    public void Configure(EntityTypeBuilder<Group> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Groups", "identity");
        builder.HasKey(row => row.Id);
        builder.IsMultiTenant();

        builder.Property(row => row.Name).HasMaxLength(256).IsRequired();
        builder.Property(row => row.Description).HasMaxLength(1024);
        builder.Property(row => row.CreatedBy).HasMaxLength(450);
        builder.Property(row => row.LastModifiedBy).HasColumnName("ModifiedBy").HasMaxLength(450);
        builder.Property(row => row.DeletedBy).HasMaxLength(450);
        builder.Property(row => row.CreatedOnUtc).HasColumnName("CreatedAt").HasDefaultValueSql("CURRENT_TIMESTAMP");
        builder.Property(row => row.LastModifiedOnUtc).HasColumnName("ModifiedAt");

        builder.HasIndex(row => row.Name);
        builder.HasIndex(row => row.IsDefault);
        builder.HasIndex(row => row.IsDeleted);
    }
}
