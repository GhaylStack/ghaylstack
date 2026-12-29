using GhaylStack.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Catalog.Data.Configurations;

public sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Products", "catalog");
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.ThumbnailUrl);
        builder.Ignore(row => row.DomainEvents);

        builder.Property(row => row.Sku).HasMaxLength(64).IsRequired();
        builder.Property(row => row.Name).HasMaxLength(200).IsRequired();
        builder.Property(row => row.Slug).HasMaxLength(220).IsRequired();
        builder.Property(row => row.Description).HasMaxLength(4000);
        builder.Property(row => row.BrandId).IsRequired();
        builder.Property(row => row.CategoryId).IsRequired();
        builder.Property(row => row.Stock).IsRequired();
        builder.Property(row => row.IsActive).IsRequired();
        builder.Property(row => row.DeletedBy).HasMaxLength(64);

        builder.OwnsOne(row => row.Price, money =>
        {
            money.Property(row => row.Amount).HasColumnName("PriceAmount").HasPrecision(18, 4).IsRequired();
            money.Property(row => row.Currency).HasColumnName("PriceCurrency").HasMaxLength(3).IsRequired();
        });
        builder.Navigation(row => row.Price).IsRequired();

        builder.HasMany(row => row.Images)
            .WithOne()
            .HasForeignKey(image => image.ProductId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(row => row.Images).AutoInclude();

        builder.HasIndex(row => row.Sku)
            .IsUnique()
            .HasFilter("\"IsDeleted\" = FALSE");
        builder.HasIndex(row => row.Slug)
            .IsUnique()
            .HasFilter("\"IsDeleted\" = FALSE");
        builder.HasIndex(row => row.BrandId);
        builder.HasIndex(row => row.CategoryId);
        builder.HasIndex(row => row.IsDeleted);
    }
}
