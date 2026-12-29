using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Identity.Contracts.Authorization;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.DeleteRole;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.GetRole;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.GetRoleWithPermissions;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.GetRoles;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.UpdatePermissions;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.UpsertRole;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Identity.Features.v1.Roles.DeleteRole
{
    public static class DeleteRoleEndpoint
    {
        public static RouteHandlerBuilder MapDeleteRoleEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/roles/{id:guid}",
                static (string id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.NoContent(mediator.Send(new DeleteRoleCommand(id), cancellationToken)))
                .RequirePermission(IdentityPermissions.Roles.Delete)
                .DescribeOperation(
                    "DeleteRole",
                    "Delete role by ID",
                    "Remove an existing role by its unique identifier.")
                .Reports(204, 401, 403);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Roles.GetRoleById
{
    public static class GetRoleByIdEndpoint
    {
        public static RouteHandlerBuilder MapGetRoleByIdEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/roles/{id:guid}",
                static (string id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new GetRoleQuery(id), cancellationToken)))
                .RequirePermission(IdentityPermissions.Roles.View)
                .DescribeOperation(
                    "GetRole",
                    "Get role by ID",
                    "Retrieve details of a specific role by its unique identifier.")
                .Reports<RoleDto>(200, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Roles.GetRoleWithPermissions
{
    public static class GetRolePermissionsEndpoint
    {
        public static RouteHandlerBuilder MapGetRolePermissionsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/{id:guid}/permissions",
                static (string id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new GetRoleWithPermissionsQuery(id), cancellationToken)))
                .RequirePermission(IdentityPermissions.Roles.View)
                .DescribeOperation(
                    "GetRolePermissions",
                    "Get role permissions",
                    "Retrieve a role along with its assigned permissions.")
                .Reports<RoleDto>(200, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Roles.GetRoles
{
    public static class GetRolesEndpoint
    {
        public static RouteHandlerBuilder MapGetRolesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/roles",
                static (
                    [AsParameters] GetRolesQuery query,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(query, cancellationToken)))
                .RequirePermission(IdentityPermissions.Roles.View)
                .DescribeOperation(
                    "ListRoles",
                    "List roles (paged)",
                    "Retrieve roles available for the current tenant. Pageable via PageNumber/PageSize; filterable via Search (case-insensitive substring against name + description).")
                .Reports<PagedResponse<RoleDto>>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Roles.UpdateRolePermissions
{
    public static class UpdateRolePermissionsEndpoint
    {
        public static RouteHandlerBuilder MapUpdateRolePermissionsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPut("/{id}/permissions",
                static async Task<Results<Ok<string>, BadRequest>> (
                    string id,
                    [FromBody] UpdatePermissionsCommand request,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    if (!string.Equals(id, request.RoleId, StringComparison.Ordinal))
                    {
                        return TypedResults.BadRequest();
                    }
                    return TypedResults.Ok(await mediator.Send(request, cancellationToken).ConfigureAwait(false));
                })
                .RequirePermission(IdentityPermissions.Roles.Update)
                .DescribeOperation(
                    "UpdateRolePermissions",
                    "Update role permissions",
                    "Replace the set of permissions assigned to a role.")
                .Reports<string>(200, 400, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Roles.UpsertRole
{
    public static class CreateOrUpdateRoleEndpoint
    {
        public static RouteHandlerBuilder MapCreateOrUpdateRoleEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/roles",
                static (
                    IMediator mediator,
                    [FromBody] UpsertRoleCommand request,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(request, cancellationToken)))
                .RequirePermission(IdentityPermissions.Roles.Create)
                .DescribeOperation(
                    "CreateOrUpdateRole",
                    "Create or update role",
                    "Create a new role or update an existing role's name and description.")
                .Reports<RoleDto>(200, 401, 403);
    }
}
