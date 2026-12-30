using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Identity.Contracts.Authorization;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ToggleUserStatus;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Identity.Features.v1.Users.ToggleUserStatus;

public static class ToggleUserStatusEndpoint
{
    internal static RouteHandlerBuilder MapToggleUserStatusEndpoint(this IEndpointRouteBuilder endpoints)
        => endpoints.MapPatch("/users/{id:guid}", ApplyStatusAsync)
            .RequirePermission(IdentityPermissions.Users.Update)
            .DescribeOperation("ToggleUserStatus", "Toggle user status", "Activate or deactivate a user account.")
            .Reports(StatusCodes.Status204NoContent, StatusCodes.Status401Unauthorized,
                StatusCodes.Status403Forbidden, StatusCodes.Status400BadRequest);

    private static async Task<Results<NoContent, BadRequest>> ApplyStatusAsync(
        string id,
        [FromBody] ToggleUserStatusCommand command,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(id, command.UserId, StringComparison.Ordinal))
        {
            if (!string.IsNullOrWhiteSpace(command.UserId))
            {
                return TypedResults.BadRequest();
            }

            command.UserId = id;
        }

        await mediator.Send(command, cancellationToken).ConfigureAwait(false);
        return TypedResults.NoContent();
    }
}
