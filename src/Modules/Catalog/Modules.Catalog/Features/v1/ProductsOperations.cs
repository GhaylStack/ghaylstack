using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Catalog.Contracts.Authorization;
using GhaylStack.Modules.Catalog.Contracts.Dtos;
using GhaylStack.Modules.Catalog.Contracts.v1.Products;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.AddProductImage;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.RemoveProductImage;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.ReorderProductImages;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.SetProductThumbnail;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Diagnostics.CodeAnalysis;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.AddProductImage
{
    public static class AddProductImageEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record AddImageBody(Guid? FileAssetId, string Url);

        internal static RouteHandlerBuilder MapAddProductImageEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/products/{productId:guid}/images",
                static (Guid productId, [FromBody] AddImageBody body, IMediator mediator, CancellationToken ct) =>
                {
                    var message = new AddProductImageCommand(productId, body.FileAssetId, body.Url);
                    return HttpReply.Value(mediator.Send(message, ct));
                })
                .RequirePermission(CatalogPermissions.Products.Update)
                .DescribeOperation("AddProductImage", "Attach an image to a product")
                .Reports<ProductImageDto>(200, 404);
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Products.AdjustProductStock
{
    public static class AdjustProductStockEndpoint
    {
        internal static RouteHandlerBuilder MapAdjustProductStockEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPatch("/products/{productId:guid}/stock",
                static async Task<IResult> (
                    Guid productId,
                    AdjustProductStockCommand body,
                    IMediator mediator,
                    CancellationToken ct) =>
                {
                    ArgumentNullException.ThrowIfNull(body);
                    var value = await mediator.Send(body with { ProductId = productId }, ct).ConfigureAwait(false);
                    return Results.Ok(new { stock = value });
                })
                .RequirePermission(CatalogPermissions.Products.AdjustStock)
                .DescribeOperation("AdjustProductStock", "Adjust product stock by a delta (+/-)");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Products.ChangeProductPrice
{
    public static class ChangeProductPriceEndpoint
    {
        internal static RouteHandlerBuilder MapChangeProductPriceEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPatch("/products/{productId:guid}/price",
                static (Guid productId, ChangeProductPriceCommand body, IMediator mediator, CancellationToken ct) =>
                {
                    ArgumentNullException.ThrowIfNull(body);
                    return HttpReply.Value(mediator.Send(body with { ProductId = productId }, ct));
                })
                .RequirePermission(CatalogPermissions.Products.Update)
                .DescribeOperation("ChangeProductPrice", "Change a product's price");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Products.CreateProduct
{
    public static class CreateProductEndpoint
    {
        internal static RouteHandlerBuilder MapCreateProductEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/products",
                static (CreateProductCommand command, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(command, ct)))
                .RequirePermission(CatalogPermissions.Products.Create)
                .WithIdempotency()
                .DescribeOperation("CreateProduct", "Create a product");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Products.DeleteProduct
{
    public static class DeleteProductEndpoint
    {
        internal static RouteHandlerBuilder MapDeleteProductEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/products/{productId:guid}",
                static (Guid productId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Empty(mediator.Send(new DeleteProductCommand(productId), ct)))
                .RequirePermission(CatalogPermissions.Products.Delete)
                .DescribeOperation("DeleteProduct", "Delete a product");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Products.GetProductById
{
    public static class GetProductByIdEndpoint
    {
        internal static RouteHandlerBuilder MapGetProductByIdEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/products/{productId:guid}",
                static (Guid productId, IMediator mediator, CancellationToken ct) =>
                    mediator.Send(new GetProductByIdQuery(productId), ct))
                .RequirePermission(CatalogPermissions.Products.View)
                .DescribeOperation("GetProductById", "Get a product by id");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Products.ListTrashedProducts
{
    public static class ListTrashedProductsEndpoint
    {
        internal static RouteHandlerBuilder MapListTrashedProductsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/products/trash",
                static (int? pageNumber, int? pageSize, IMediator mediator, CancellationToken ct) =>
                {
                    var message = new ListTrashedProductsQuery(pageNumber ?? 1, pageSize ?? 20);
                    return HttpReply.Value(mediator.Send(message, ct));
                })
                .RequirePermission(CatalogPermissions.Products.Restore)
                .DescribeOperation("ListTrashedProducts", "List soft-deleted products");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Products.RemoveProductImage
{
    public static class RemoveProductImageEndpoint
    {
        internal static RouteHandlerBuilder MapRemoveProductImageEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/products/{productId:guid}/images/{imageId:guid}",
                static (Guid productId, Guid imageId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Empty(mediator.Send(new RemoveProductImageCommand(productId, imageId), ct)))
                .RequirePermission(CatalogPermissions.Products.Update)
                .DescribeOperation("RemoveProductImage", "Detach an image from a product")
                .Reports(204, 404);
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Products.ReorderProductImages
{
    public static class ReorderProductImagesEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record ReorderBody(IReadOnlyList<Guid> OrderedImageIds);

        internal static RouteHandlerBuilder MapReorderProductImagesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPut("/products/{productId:guid}/images/order",
                static (Guid productId, [FromBody] ReorderBody body, IMediator mediator, CancellationToken ct) =>
                {
                    var message = new ReorderProductImagesCommand(productId, body.OrderedImageIds);
                    return HttpReply.Empty(mediator.Send(message, ct));
                })
                .RequirePermission(CatalogPermissions.Products.Update)
                .DescribeOperation("ReorderProductImages", "Set the sort order of a product's images")
                .Reports(204, 404);
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Products.RestoreProduct
{
    public static class RestoreProductEndpoint
    {
        internal static RouteHandlerBuilder MapRestoreProductEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/products/{productId:guid}/restore",
                static (Guid productId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new RestoreProductCommand(productId), ct)))
                .RequirePermission(CatalogPermissions.Products.Restore)
                .WithIdempotency()
                .DescribeOperation("RestoreProduct", "Restore a soft-deleted product");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Products.SearchProducts
{
    public static class SearchProductsEndpoint
    {
        internal static RouteHandlerBuilder MapSearchProductsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/products",
                static (
                    string? search,
                    Guid? brandId,
                    Guid? categoryId,
                    bool? isActive,
                    int pageNumber,
                    int pageSize,
                    string? sortBy,
                    string? sortDir,
                    IMediator mediator,
                    CancellationToken ct) =>
                {
                    var message = new SearchProductsQuery(
                        search,
                        brandId,
                        categoryId,
                        isActive,
                        pageNumber == 0 ? 1 : pageNumber,
                        pageSize == 0 ? 20 : pageSize,
                        sortBy,
                        sortDir);
                    return mediator.Send(message, ct);
                })
                .RequirePermission(CatalogPermissions.Products.View)
                .DescribeOperation(
                    "SearchProducts",
                    "Search products (paged, filter by brand/category/active, sortable)");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Products.SetProductThumbnail
{
    public static class SetProductThumbnailEndpoint
    {
        internal static RouteHandlerBuilder MapSetProductThumbnailEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPut("/products/{productId:guid}/images/{imageId:guid}/thumbnail",
                static (Guid productId, Guid imageId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Empty(mediator.Send(new SetProductThumbnailCommand(productId, imageId), ct)))
                .RequirePermission(CatalogPermissions.Products.Update)
                .DescribeOperation("SetProductThumbnail", "Promote a product image to thumbnail (cover)")
                .Reports(204, 404);
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Products.UpdateProduct
{
    public static class UpdateProductEndpoint
    {
        internal static RouteHandlerBuilder MapUpdateProductEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPut("/products/{productId:guid}",
                static (Guid productId, UpdateProductCommand body, IMediator mediator, CancellationToken ct) =>
                {
                    ArgumentNullException.ThrowIfNull(body);
                    return HttpReply.Value(mediator.Send(body with { ProductId = productId }, ct));
                })
                .RequirePermission(CatalogPermissions.Products.Update)
                .DescribeOperation("UpdateProduct", "Update a product");
    }
}
