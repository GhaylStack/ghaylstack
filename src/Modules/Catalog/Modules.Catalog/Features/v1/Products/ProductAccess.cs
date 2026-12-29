using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Products;

internal static class ProductAccess
{
    internal static async Task<Product> RequiredAsync(
        this IQueryable<Product> source, Guid productId, CancellationToken cancellationToken) =>
        await source.SingleOrDefaultAsync(p => p.Id == productId, cancellationToken).ConfigureAwait(false)
            ?? throw CatalogErrors.MissingProduct(productId);

    internal static Task<Product> WithImagesAsync(
        this CatalogDbContext db, Guid productId, CancellationToken cancellationToken) =>
        db.Products.Include(p => p.Images).RequiredAsync(productId, cancellationToken);

    internal static void RequireImage(this Product product, Guid imageId)
    {
        if (!product.Images.Any(image => image.Id == imageId))
        {
            throw CatalogErrors.MissingImage(imageId, product.Id);
        }
    }

    internal static async Task RequireReferencesAsync(
        this CatalogDbContext db, Guid brandId, Guid categoryId, Product? current, CancellationToken cancellationToken)
    {
        // Existing links can point to archived labels, but must still belong to this
        // tenant. New associations require visible labels.
        var brands = brandId == current?.BrandId
            ? db.Brands.IgnoreQueryFilters([QueryFilters.SoftDelete])
            : db.Brands;
        if (!await brands.AnyAsync(b => b.Id == brandId, cancellationToken).ConfigureAwait(false))
        {
            throw CatalogErrors.MissingBrand(brandId);
        }

        var categories = categoryId == current?.CategoryId
            ? db.Categories.IgnoreQueryFilters([QueryFilters.SoftDelete])
            : db.Categories;
        if (!await categories.AnyAsync(c => c.Id == categoryId, cancellationToken).ConfigureAwait(false))
        {
            throw CatalogErrors.MissingCategory(categoryId);
        }
    }
}
