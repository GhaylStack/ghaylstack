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
            .Localized<CatalogResources>("Catalog.ProductImageNotFound", imageId, productId);

    internal static CustomException AnotherProductNameAlreadyExists(string name) =>
        Conflict($"Another product with name '{name}' already exists.")
            .Localized<CatalogResources>("Catalog.AnotherProductNameAlreadyExists", [name]);

    internal static CustomException ProductNameAlreadyExists(string name) =>
        Conflict($"A product with name '{name}' already exists.")
            .Localized<CatalogResources>("Catalog.ProductNameAlreadyExists", [name]);

    internal static CustomException ProductSkuAlreadyExists(string sku) =>
        Conflict($"A product with SKU '{sku}' already exists.")
            .Localized<CatalogResources>("Catalog.ProductSkuAlreadyExists", [sku]);

    internal static CustomException AnotherBrandNameAlreadyExists(string name) =>
        Conflict($"Another brand with name '{name}' already exists.")
            .Localized<CatalogResources>("Catalog.AnotherBrandNameAlreadyExists", [name]);

    internal static CustomException AnotherCategoryNameAlreadyExists(string name) =>
        Conflict($"Another category with name '{name}' already exists.")
            .Localized<CatalogResources>("Catalog.AnotherCategoryNameAlreadyExists", [name]);

    internal static CustomException BrandNameAlreadyExists(string name) =>
        Conflict($"A brand with name '{name}' already exists.")
            .Localized<CatalogResources>("Catalog.BrandNameAlreadyExists", [name]);

    internal static CustomException CategoryHasChildren() =>
        Conflict("Cannot delete a category that has child categories. Move or remove the children first.")
            .Localized<CatalogResources>("Catalog.CategoryHasChildren");

    internal static CustomException CategoryNameAlreadyExists(string name) =>
        Conflict($"A category with name '{name}' already exists.")
            .Localized<CatalogResources>("Catalog.CategoryNameAlreadyExists", [name]);

    private static CustomException Conflict(string message) =>
        new(message, errors: null, HttpStatusCode.Conflict);
}
