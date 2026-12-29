using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Identity.Contracts.Authorization;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.AdminRevokeAllSessions;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.AdminRevokeSession;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.GetMySessions;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.GetTenantSessions;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.GetUserSessions;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.RevokeAllSessions;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.RevokeSession;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.AdminRevokeAllSessions
{
    public static class AdminRevokeAllSessionsEndpoint
    {
        internal static RouteHandlerBuilder MapAdminRevokeAllSessionsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/users/{userId:guid}/sessions/revoke-all",
                static (
                    Guid userId,
                    AdminRevokeAllSessionsCommand? command,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    Revoke(userId, command, mediator, static count => new { RevokedCount = count }, cancellationToken))
                .RequirePermission(IdentityPermissions.Sessions.RevokeAll)
                .DescribeOperation(
                    "AdminRevokeAllSessions",
                    "Revoke all user's sessions (Admin)",
                    "Revoke all sessions for a specific user. Requires admin permission.")
                .Reports(200, 401, 403);

        // Keep the anonymous success payload while exposing the pre-dispatch 400 in endpoint metadata.
        private static async Task<Results<Ok<T>, BadRequest>> Revoke<T>(
            Guid userId,
            AdminRevokeAllSessionsCommand? command,
            IMediator mediator,
            Func<int, T> response,
            CancellationToken cancellationToken)
        {
            // Omitted identifiers in an empty or reason-only body bind as Guid.Empty.
            if (command is not null && command.UserId != Guid.Empty && command.UserId != userId)
            {
                return TypedResults.BadRequest();
            }

            var request = new AdminRevokeAllSessionsCommand(userId, command?.Reason);
            var count = await mediator.Send(request, cancellationToken).ConfigureAwait(false);
            return TypedResults.Ok(response(count));
        }
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.AdminRevokeSession
{
    public static class AdminRevokeSessionEndpoint
    {
        internal static RouteHandlerBuilder MapAdminRevokeSessionEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/users/{userId:guid}/sessions/{sessionId:guid}",
                static async Task<Results<NoContent, NotFound>> (
                    Guid userId,
                    Guid sessionId,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    await mediator.Send(new AdminRevokeSessionCommand(userId, sessionId), cancellationToken).ConfigureAwait(false)
                        ? TypedResults.NoContent()
                        : TypedResults.NotFound())
                .RequirePermission(IdentityPermissions.Sessions.RevokeAll)
                .DescribeOperation(
                    "AdminRevokeSession",
                    "Revoke a user's session (Admin)",
                    "Revoke a specific session for a user. Requires admin permission.")
                .Reports(204, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.GetMySessions
{
    public static class GetMySessionsEndpoint
    {
        internal static RouteHandlerBuilder MapGetMySessionsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/sessions/me",
                static (CancellationToken cancellationToken, IMediator mediator) =>
                    HttpReply.Ok(mediator.Send(new GetMySessionsQuery(), cancellationToken)))
                .RequirePermission(IdentityPermissions.Sessions.View)
                .DescribeOperation(
                    "GetMySessions",
                    "Get current user's sessions",
                    "Retrieve all active sessions for the currently authenticated user.")
                .Reports<IEnumerable<UserSessionDto>>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.GetTenantSessions
{
    public static class GetTenantSessionsEndpoint
    {
        internal static RouteHandlerBuilder MapGetTenantSessionsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/sessions",
                static (
                    bool? includeInactive,
                    string? search,
                    int? pageNumber,
                    int? pageSize,
                    IMediator mediator,
                    CancellationToken ct) =>
                {
                    var message = new GetTenantSessionsQuery
                    {
                        IncludeInactive = includeInactive ?? false,
                        Search = search,
                        PageNumber = pageNumber ?? 1,
                        PageSize = pageSize ?? 50
                    };
                    return HttpReply.Ok(mediator.Send(message, ct));
                })
                .RequirePermission(IdentityPermissions.Sessions.ViewAll)
                .DescribeOperation(
                    "GetTenantSessions",
                    "List all sessions in the current tenant (Admin)",
                    "Returns paged sessions across the tenant, filterable by active state and a free-text search across user name, email, and IP address.")
                .Reports<PagedResponse<UserSessionDto>>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.GetUserSessions
{
    public static class GetUserSessionsEndpoint
    {
        internal static RouteHandlerBuilder MapGetUserSessionsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/users/{userId:guid}/sessions",
                static (Guid userId, CancellationToken cancellationToken, IMediator mediator) =>
                    HttpReply.Ok(mediator.Send(new GetUserSessionsQuery(userId), cancellationToken)))
                .RequirePermission(IdentityPermissions.Sessions.ViewAll)
                .DescribeOperation(
                    "GetUserSessions",
                    "Get user's sessions (Admin)",
                    "Retrieve all active sessions for a specific user. Requires admin permission.")
                .Reports<IEnumerable<UserSessionDto>>(200, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.RevokeAllSessions
{
    public static class RevokeAllSessionsEndpoint
    {
        internal static RouteHandlerBuilder MapRevokeAllSessionsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/sessions/revoke-all",
                static async (
                    RevokeAllSessionsCommand? command,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    var value = await mediator.Send(command ?? new RevokeAllSessionsCommand(), cancellationToken).ConfigureAwait(false);
                    return TypedResults.Ok(new { RevokedCount = value });
                })
                .RequirePermission(IdentityPermissions.Sessions.Revoke)
                .DescribeOperation(
                    "RevokeAllSessions",
                    "Revoke all sessions",
                    "Revoke all sessions for the currently authenticated user except the current one.")
                .Reports(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.RevokeSession
{
    public static class RevokeSessionEndpoint
    {
        internal static RouteHandlerBuilder MapRevokeSessionEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/sessions/{sessionId:guid}",
                static async Task<Results<NoContent, NotFound>> (
                    Guid sessionId,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    await mediator.Send(new RevokeSessionCommand(sessionId), cancellationToken).ConfigureAwait(false)
                        ? TypedResults.NoContent()
                        : TypedResults.NotFound())
                .RequirePermission(IdentityPermissions.Sessions.Revoke)
                .DescribeOperation(
                    "RevokeSession",
                    "Revoke a session",
                    "Revoke a specific session for the currently authenticated user.")
                .Reports(204, 401, 403, 404);
    }
}
