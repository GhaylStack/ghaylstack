using System;
using GhaylStack.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Catalog.Data.Configurations;

public sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Products", "catalog").HasKey(product => product.Id);
        builder.Ignore(product => product.DomainEvents);
        ConfigureIdentifiers(builder);
        builder.Property(product => product.Name).HasMaxLength(200).IsRequired();
        builder.Property(product => product.Description).HasMaxLength(4000).IsRequired(false);
        builder.Property(product => product.Stock).IsRequired();
        builder.Property(product => product.IsActive).IsRequired();
        builder.Property(product => product.BrandId).IsRequired();
        builder.HasIndex(product => product.BrandId);
        builder.Property(product => product.CategoryId).IsRequired();
        builder.HasIndex(product => product.CategoryId);

        var price = builder.OwnsOne(product => product.Price);
        price.Property(value => value.Amount).HasColumnName("PriceAmount").HasPrecision(18, 4).IsRequired();
        price.Property(value => value.Currency).HasColumnName("PriceCurrency").HasMaxLength(3).IsRequired();
        builder.Navigation(product => product.Price).IsRequired();

        builder.Ignore(product => product.ThumbnailUrl);
        builder.HasMany(product => product.Images)
            .WithOne()
            .HasForeignKey(image => image.ProductId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(product => product.Images).AutoInclude();
    }

    private static void ConfigureIdentifiers(EntityTypeBuilder<Product> builder)
    {
        const string live = "\"IsDeleted\" = FALSE";
        builder.Property(product => product.DeletedBy).HasMaxLength(64).IsRequired(false);
        builder.HasIndex(product => product.IsDeleted);

        // Catalog's tenant convention adds TenantId to these unique indexes.
        builder.Property(product => product.Sku).HasMaxLength(64).IsRequired();
        builder.HasIndex(product => product.Sku).IsUnique().HasFilter(live);
        builder.Property(product => product.Slug).HasMaxLength(220).IsRequired();
        builder.HasIndex(product => product.Slug).IsUnique().HasFilter(live);
    }
}
