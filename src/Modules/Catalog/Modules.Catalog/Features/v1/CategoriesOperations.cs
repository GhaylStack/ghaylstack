using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Catalog.Contracts.Authorization;
using GhaylStack.Modules.Catalog.Contracts.v1.Categories;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.CreateCategory
{
    public static class CreateCategoryEndpoint
    {
        internal static RouteHandlerBuilder MapCreateCategoryEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/categories",
                static (CreateCategoryCommand command, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(command, ct)))
                .RequirePermission(CatalogPermissions.Categories.Create)
                .WithIdempotency()
                .DescribeOperation("CreateCategory", "Create a category");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.DeleteCategory
{
    public static class DeleteCategoryEndpoint
    {
        internal static RouteHandlerBuilder MapDeleteCategoryEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/categories/{categoryId:guid}",
                static (Guid categoryId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Empty(mediator.Send(new DeleteCategoryCommand(categoryId), ct)))
                .RequirePermission(CatalogPermissions.Categories.Delete)
                .DescribeOperation("DeleteCategory", "Delete a category");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.GetCategoryById
{
    public static class GetCategoryByIdEndpoint
    {
        internal static RouteHandlerBuilder MapGetCategoryByIdEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/categories/{categoryId:guid}",
                static (Guid categoryId, IMediator mediator, CancellationToken ct) =>
                    mediator.Send(new GetCategoryByIdQuery(categoryId), ct))
                .RequirePermission(CatalogPermissions.Categories.View)
                .DescribeOperation("GetCategoryById", "Get a category by id");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.GetCategoryTree
{
    public static class GetCategoryTreeEndpoint
    {
        internal static RouteHandlerBuilder MapGetCategoryTreeEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/categories/tree",
                static (IMediator mediator, CancellationToken ct) =>
                    mediator.Send(new GetCategoryTreeQuery(), ct))
                .RequirePermission(CatalogPermissions.Categories.View)
                .DescribeOperation("GetCategoryTree", "Get the full category tree");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.ListTrashedCategories
{
    public static class ListTrashedCategoriesEndpoint
    {
        internal static RouteHandlerBuilder MapListTrashedCategoriesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/categories/trash",
                static (int? pageNumber, int? pageSize, IMediator mediator, CancellationToken ct) =>
                {
                    var message = new ListTrashedCategoriesQuery(pageNumber ?? 1, pageSize ?? 20);
                    return HttpReply.Value(mediator.Send(message, ct));
                })
                .RequirePermission(CatalogPermissions.Categories.Restore)
                .DescribeOperation("ListTrashedCategories", "List soft-deleted categories");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.RestoreCategory
{
    public static class RestoreCategoryEndpoint
    {
        internal static RouteHandlerBuilder MapRestoreCategoryEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/categories/{categoryId:guid}/restore",
                static (Guid categoryId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new RestoreCategoryCommand(categoryId), ct)))
                .RequirePermission(CatalogPermissions.Categories.Restore)
                .WithIdempotency()
                .DescribeOperation("RestoreCategory", "Restore a soft-deleted category");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.SearchCategories
{
    public static class SearchCategoriesEndpoint
    {
        internal static RouteHandlerBuilder MapSearchCategoriesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/categories",
                static (
                    string? search,
                    Guid? parentCategoryId,
                    int pageNumber,
                    int pageSize,
                    string? sortBy,
                    string? sortDir,
                    IMediator mediator,
                    CancellationToken ct) =>
                {
                    var message = new SearchCategoriesQuery(
                        search,
                        parentCategoryId,
                        pageNumber == 0 ? 1 : pageNumber,
                        pageSize == 0 ? 50 : pageSize,
                        sortBy,
                        sortDir);
                    return mediator.Send(message, ct);
                })
                .RequirePermission(CatalogPermissions.Categories.View)
                .DescribeOperation("SearchCategories", "Search categories (paged, filter by parent, sortable)");
    }
}

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.UpdateCategory
{
    public static class UpdateCategoryEndpoint
    {
        internal static RouteHandlerBuilder MapUpdateCategoryEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPut("/categories/{categoryId:guid}",
                static (Guid categoryId, UpdateCategoryCommand body, IMediator mediator, CancellationToken ct) =>
                {
                    ArgumentNullException.ThrowIfNull(body);
                    return HttpReply.Value(mediator.Send(body with { CategoryId = categoryId }, ct));
                })
                .RequirePermission(CatalogPermissions.Categories.Update)
                .DescribeOperation("UpdateCategory", "Update a category");
    }
}
