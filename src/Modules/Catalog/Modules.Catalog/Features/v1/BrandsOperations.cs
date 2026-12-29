using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Catalog.Contracts.Authorization;
using GhaylStack.Modules.Catalog.Contracts.v1.Brands;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Catalog.Features.v1.Brands.CreateBrand
{
    public static class CreateBrandEndpoint
    {
        internal static RouteHandlerBuilder MapCreateBrandEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/brands",
                static (CreateBrandCommand command, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(command, ct)))
                .RequirePermission(CatalogPermissions.Brands.Create)
                .WithIdempotency()
                .DescribeOperation("CreateBrand", "Create a brand");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Brands.DeleteBrand
{
    public static class DeleteBrandEndpoint
    {
        internal static RouteHandlerBuilder MapDeleteBrandEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/brands/{brandId:guid}",
                static (Guid brandId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Empty(mediator.Send(new DeleteBrandCommand(brandId), ct)))
                .RequirePermission(CatalogPermissions.Brands.Delete)
                .DescribeOperation("DeleteBrand", "Delete a brand");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Brands.GetBrandById
{
    public static class GetBrandByIdEndpoint
    {
        internal static RouteHandlerBuilder MapGetBrandByIdEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/brands/{brandId:guid}",
                static (Guid brandId, IMediator mediator, CancellationToken ct) =>
                    mediator.Send(new GetBrandByIdQuery(brandId), ct))
                .RequirePermission(CatalogPermissions.Brands.View)
                .DescribeOperation("GetBrandById", "Get a brand by id");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Brands.ListTrashedBrands
{
    public static class ListTrashedBrandsEndpoint
    {
        internal static RouteHandlerBuilder MapListTrashedBrandsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/brands/trash",
                static (int? pageNumber, int? pageSize, IMediator mediator, CancellationToken ct) =>
                {
                    var message = new ListTrashedBrandsQuery(pageNumber ?? 1, pageSize ?? 20);
                    return HttpReply.Value(mediator.Send(message, ct));
                })
                .RequirePermission(CatalogPermissions.Brands.Restore)
                .DescribeOperation("ListTrashedBrands", "List soft-deleted brands");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Brands.RestoreBrand
{
    public static class RestoreBrandEndpoint
    {
        internal static RouteHandlerBuilder MapRestoreBrandEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/brands/{brandId:guid}/restore",
                static (Guid brandId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new RestoreBrandCommand(brandId), ct)))
                .RequirePermission(CatalogPermissions.Brands.Restore)
                .WithIdempotency()
                .DescribeOperation("RestoreBrand", "Restore a soft-deleted brand");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Brands.SearchBrands
{
    public static class SearchBrandsEndpoint
    {
        internal static RouteHandlerBuilder MapSearchBrandsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/brands",
                static (
                    string? search,
                    int pageNumber,
                    int pageSize,
                    string? sortBy,
                    string? sortDir,
                    IMediator mediator,
                    CancellationToken ct) =>
                {
                    var message = new SearchBrandsQuery(
                        search,
                        pageNumber == 0 ? 1 : pageNumber,
                        pageSize == 0 ? 20 : pageSize,
                        sortBy,
                        sortDir);
                    return mediator.Send(message, ct);
                })
                .RequirePermission(CatalogPermissions.Brands.View)
                .DescribeOperation("SearchBrands", "Search brands (paged, sortable)");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Brands.UpdateBrand
{
    public static class UpdateBrandEndpoint
    {
        internal static RouteHandlerBuilder MapUpdateBrandEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPut("/brands/{brandId:guid}",
                static (Guid brandId, UpdateBrandCommand body, IMediator mediator, CancellationToken ct) =>
                {
                    ArgumentNullException.ThrowIfNull(body);
                    return HttpReply.Value(mediator.Send(body with { BrandId = brandId }, ct));
                })
                .RequirePermission(CatalogPermissions.Brands.Update)
                .DescribeOperation("UpdateBrand", "Update a brand");
    }
}
