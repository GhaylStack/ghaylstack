using System.Net;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Catalog.Localization;

namespace GhaylStack.Modules.Catalog.Features.v1;

internal static class CatalogErrors
{
    internal static CustomException MissingBrand(Guid id) =>
        new NotFoundException($"Brand {id} not found.")
            .Localized<CatalogResources>("Catalog.BrandNotFound", [id]);

    internal static CustomException MissingCategory(Guid id) =>
        new NotFoundException($"Category {id} not found.")
            .Localized<CatalogResources>("Catalog.CategoryNotFound", [id]);

    internal static CustomException MissingProduct(Guid id) =>
        new NotFoundException($"Product {id} not found.")
            .Localized<CatalogResources>("Catalog.ProductNotFound", [id]);

    internal static CustomException MissingImage(Guid imageId, Guid productId) =>
        new NotFoundException($"Image {imageId} not found on product {productId}.")
            .Localized<CatalogResources>("Catalog.ProductImageNotFound", [imageId, productId]);

    internal static CustomException Conflict(string key, string message, params object[] arguments) =>
        new CustomException(message, errors: null, HttpStatusCode.Conflict)
            .Localized<CatalogResources>(key, arguments);
}
