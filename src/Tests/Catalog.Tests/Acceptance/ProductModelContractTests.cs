using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Data.Configurations;
using GhaylStack.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace GhaylStack.Tests.Catalog.Acceptance;

public sealed class ProductModelContractTests
{
    private const string LiveRows = "\"IsDeleted\" = FALSE";
    private static readonly StoreObjectIdentifier Products = StoreObjectIdentifier.Table("Products", "catalog");

    [Fact]
    public void ConfigurationRejectsMissingBuilder() =>
        Assert.Throws<ArgumentNullException>("builder", () => new ProductConfiguration().Configure(null!));

    [Fact]
    public void ProductsKeepTheirScalarContractAndExcludeDerivedState()
    {
        var product = ProductModel();
        var id = Column<Guid>(product, "Id");
        Assert.Equal(ValueGenerated.OnAdd, id.ValueGenerated);
        var key = Assert.Single(product.GetKeys());
        Assert.Same(key, product.FindPrimaryKey());
        Assert.Equal("PK_Products", key.GetName());
        Assert.Same(id, Assert.Single(key.Properties));
        Column<string>(product, "Sku", length: 64);
        Column<string>(product, "Name", length: 200);
        Column<string>(product, "Slug", length: 220);
        Column<string>(product, "Description", length: 4000, optional: true);
        Column<Guid>(product, "BrandId");
        Column<Guid>(product, "CategoryId");
        Column<int>(product, "Stock");
        Column<bool>(product, "IsActive");
        Column<bool>(product, "IsDeleted");
        Column<string>(product, "DeletedBy", length: 64, optional: true);
        Column<DateTimeOffset?>(product, "DeletedOnUtc", optional: true);
        Column<DateTime>(product, "CreatedAtUtc");
        Column<DateTime?>(product, "UpdatedAtUtc", optional: true);
        foreach (var name in new[] { "DomainEvents", "ThumbnailUrl", "Brand", "Category" })
        {
            Assert.Null(product.FindProperty(name));
            Assert.Null(product.FindNavigation(name));
            Assert.Null(product.FindComplexProperty(name));
        }
    }

    [Fact]
    public void RequiredPriceSharesTheProductRowWithAThreeCharacterCurrency()
    {
        var product = ProductModel();
        var price = product.FindNavigation("Price");
        Assert.NotNull(price);
        Assert.False(price.IsCollection);
        var ownership = price.ForeignKey;
        Assert.True(ownership.IsOwnership);
        Assert.True(ownership.IsUnique);
        Assert.True(ownership.IsRequired);
        Assert.True(ownership.IsRequiredDependent);
        var money = price.TargetEntityType;
        Assert.Equal(typeof(Money), money.ClrType);
        Assert.Equal(Products.Name, money.GetTableName());
        Assert.Equal(Products.Schema, money.GetSchema());
        var amount = Column<decimal>(money, "Amount", column: "PriceAmount");
        Assert.Equal(18, amount.GetPrecision());
        Assert.Equal(4, amount.GetScale());
        Assert.Equal("numeric(18,4)", amount.GetColumnType());
        var currency = Column<string>(money, "Currency", length: 3, column: "PriceCurrency");
        Assert.False(currency.TryGetDefaultValue(out _));
        Assert.Null(currency.GetDefaultValueSql());
        var table = product.Model.GetRelationalModel().FindTable(Products.Name, Products.Schema);
        Assert.NotNull(table);
        Assert.False(table.FindColumn("PriceAmount")?.IsNullable);
        Assert.False(table.FindColumn("PriceCurrency")?.IsNullable);
    }

    [Fact]
    public void ImagesAreEagerlyLoadedAndCascadeOnPhysicalDelete()
    {
        var product = ProductModel();
        var images = product.FindNavigation("Images");
        Assert.NotNull(images);
        Assert.True(images.IsCollection);
        Assert.True(images.IsEagerLoaded);
        Assert.Equal(typeof(ProductImage), images.TargetEntityType.ClrType);
        Assert.Equal("_images", images.FieldInfo?.Name);
        Assert.Null(images.Inverse);
        var fk = images.ForeignKey;
        Assert.Same(product.FindPrimaryKey(), fk.PrincipalKey);
        Assert.Equal("ProductId", Assert.Single(fk.Properties).Name);
        Assert.True(fk.IsRequired);
        Assert.False(fk.IsOwnership);
        Assert.Equal(DeleteBehavior.Cascade, fk.DeleteBehavior);
    }

    [Fact]
    public void ProductConfigurationStartsWithTwoIndependentLiveRowConstraints()
    {
        // Isolate the configuration before the context adds tenant scope.
        var product = new ModelBuilder().Entity<Product>();
        new ProductConfiguration().Configure(product);
        var indexes = product.Metadata.GetIndexes().ToArray();
        Assert.Equal(new[] { "BrandId", "CategoryId", "IsDeleted", "Sku", "Slug" },
            indexes.Select(i => Assert.Single(i.Properties).Name).Order(StringComparer.Ordinal));
        foreach (var index in indexes)
        {
            var unique = index.Properties[0].Name is "Sku" or "Slug";
            Assert.Equal(unique, index.IsUnique);
            Assert.Equal(unique ? LiveRows : null, index.GetFilter());
        }
    }

    [Fact]
    public void ContextScopesBothLiveConstraintsToTheTenantAndKeepsTheLookupIndexes()
    {
        var product = ProductModel();
        var filters = product.GetDeclaredQueryFilters().Select(f => f.Expression?.ToString()).ToArray();
        Assert.Contains(filters, f => f?.Contains("IsDeleted", StringComparison.Ordinal) == true);
        Assert.Contains(filters, f => f?.Contains("TenantId", StringComparison.Ordinal) == true);
        var indexes = product.GetIndexes().ToArray();
        var unique = indexes.Where(i => i.IsUnique).ToArray();
        Assert.Equal(new[] { "IX_Products_Sku", "IX_Products_Slug" },
            unique.Select(i => i.GetDatabaseName()).Order(StringComparer.Ordinal));
        foreach (var field in new[] { "Sku", "Slug" })
        {
            // Tenant composition extends the key while retaining its original database name.
            var index = Assert.Single(unique, i => i.GetDatabaseName() == $"IX_Products_{field}");
            Assert.Equal(new[] { field, "TenantId" }, index.Properties.Select(p => p.Name));
            Assert.Equal(LiveRows, index.GetFilter());
        }
        foreach (var field in new[] { "BrandId", "CategoryId", "IsDeleted" })
        {
            var index = Assert.Single(indexes, i => i.Properties.Count == 1 && i.Properties[0].Name == field);
            Assert.False(index.IsUnique);
            Assert.Null(index.GetFilter());
            Assert.Equal($"IX_Products_{field}", index.GetDatabaseName());
        }
    }

    private static IEntityType ProductModel()
    {
        var tenant = Substitute.For<IMultiTenantContext<AppTenantInfo>>();
        tenant.TenantInfo.Returns(new AppTenantInfo("catalog-test", "catalog-test"));
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(tenant);
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(Environments.Production);
        var options = new DbContextOptionsBuilder<CatalogDbContext>().UseNpgsql().Options;
        using var db = new CatalogDbContext(accessor, options, Options.Create(new DatabaseOptions()), environment);
        var product = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Product));
        Assert.NotNull(product);
        Assert.Equal(Products.Schema, product.GetSchema());
        Assert.Equal(Products.Name, product.GetTableName());
        return product;
    }

    private static IProperty Column<T>(IEntityType entity, string name, int? length = null,
        bool optional = false, string? column = null)
    {
        var property = entity.FindProperty(name);
        Assert.NotNull(property);
        Assert.Equal(typeof(T), property.ClrType);
        Assert.Equal(optional, property.IsNullable);
        Assert.Equal(length, property.GetMaxLength());
        Assert.Equal(column ?? name, property.GetColumnName(Products));
        return property;
    }
}
