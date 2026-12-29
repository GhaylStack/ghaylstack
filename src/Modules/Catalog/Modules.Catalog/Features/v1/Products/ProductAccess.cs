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
        if (brandId != current?.BrandId
            && !await db.Brands.AnyAsync(b => b.Id == brandId, cancellationToken).ConfigureAwait(false))
        {
            throw CatalogErrors.MissingBrand(brandId);
        }

        if (categoryId != current?.CategoryId
            && !await db.Categories.AnyAsync(c => c.Id == categoryId, cancellationToken).ConfigureAwait(false))
        {
            throw CatalogErrors.MissingCategory(categoryId);
        }
    }
}
