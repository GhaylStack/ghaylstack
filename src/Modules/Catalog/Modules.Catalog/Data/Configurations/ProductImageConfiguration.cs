using GhaylStack.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Catalog.Data.Configurations;

public sealed class ProductImageConfiguration : IEntityTypeConfiguration<ProductImage>
{
    public void Configure(EntityTypeBuilder<ProductImage> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ProductImages", "catalog");
        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.ProductId).IsRequired();
        builder.Property(row => row.FileAssetId).IsRequired(false);
        builder.Property(row => row.Url).HasMaxLength(2048).IsRequired();
        builder.Property(row => row.IsThumbnail).IsRequired();
        builder.Property(row => row.SortOrder).IsRequired();
        builder.Property(row => row.CreatedAtUtc).IsRequired();

        builder.HasIndex(row => row.ProductId);
        builder.HasIndex(row => row.FileAssetId);
    }
}
