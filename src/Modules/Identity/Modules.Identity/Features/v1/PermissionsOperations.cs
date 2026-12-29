using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Identity.Contracts.Authorization;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Permissions.GetPermissionCatalog;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Identity.Features.v1.Permissions.GetPermissionCatalog
{
    public static class GetPermissionCatalogEndpoint
    {
        internal static RouteHandlerBuilder MapGetPermissionCatalogEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/permissions/catalog",
                static (IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new GetPermissionCatalogQuery(), cancellationToken)))
                .RequirePermission(IdentityPermissions.Roles.View)
                .DescribeOperation(
                    "GetPermissionCatalog",
                    "Get permission catalog",
                    "Returns every permission registered in the host, filtered to the caller's tenant context. Non-root tenants see the Admin set; the root tenant additionally sees the platform Root set.")
                .Reports<IReadOnlyList<PermissionCatalogEntryDto>>(200, 401, 403);
    }
}
