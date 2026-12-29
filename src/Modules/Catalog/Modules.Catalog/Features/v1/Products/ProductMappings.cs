using GhaylStack.Modules.Catalog.Contracts.Dtos;
using GhaylStack.Modules.Catalog.Domain;

namespace GhaylStack.Modules.Catalog.Features.v1.Products;

internal static class ProductMappings
{
    public static ProductDto ToDto(this Product p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var images = p.Images.OrderBy(image => image.SortOrder).Select(MapImage).ToArray();
        return new ProductDto(
            p.Id, p.Sku, p.Name, p.Slug, p.Description, p.BrandId, p.CategoryId,
            new MoneyDto(p.Price.Amount, p.Price.Currency), p.Stock, p.IsActive,
            p.ThumbnailUrl, images, p.CreatedAtUtc, p.UpdatedAtUtc, p.DeletedOnUtc, p.DeletedBy);
    }

    internal static ProductImageDto MapImage(ProductImage image) =>
        new(image.Id, image.FileAssetId, image.Url, image.IsThumbnail, image.SortOrder, image.CreatedAtUtc);
}
