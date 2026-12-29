using GhaylStack.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Catalog.Data.Configurations;

public sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Categories", "catalog");
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.DomainEvents);

        builder.Property(row => row.Name).HasMaxLength(128).IsRequired();
        builder.Property(row => row.Slug).HasMaxLength(160).IsRequired();
        builder.Property(row => row.Description).HasMaxLength(1024);
        builder.Property(row => row.DeletedBy).HasMaxLength(64);

        builder.HasIndex(row => row.Slug)
            .IsUnique()
            .HasFilter("\"IsDeleted\" = FALSE");
        builder.HasIndex(row => row.ParentCategoryId);
        builder.HasIndex(row => row.IsDeleted);
    }
}
