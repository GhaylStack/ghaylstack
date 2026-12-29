using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Identity.Contracts.Authorization;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.EndImpersonation;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.GetImpersonationGrants;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.RevokeImpersonationGrant;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.StartImpersonation;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Diagnostics.CodeAnalysis;

namespace GhaylStack.Modules.Identity.Features.v1.Impersonation.EndImpersonation
{
    public static class EndImpersonationEndpoint
    {
        internal static RouteHandlerBuilder MapEndImpersonationEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/impersonation/end",
                [Authorize] static async Task<Results<Ok<TokenResponse>, ProblemHttpResult>> (
                    [FromServices] IMediator mediator,
                    CancellationToken ct) =>
                    TypedResults.Ok(await mediator.Send(new EndImpersonationCommand(), ct).ConfigureAwait(false)))
                .DescribeOperation(
                    "EndImpersonation",
                    "End user impersonation",
                    "Returns a fresh access + refresh token for the original actor based on the act_sub/act_tenant claims embedded in the impersonation token. Callable by any authenticated impersonation session.")
                .Reports<TokenResponse>(200, 401, 400);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Impersonation.GetImpersonationGrants
{
    public static class GetImpersonationGrantsEndpoint
    {
        internal static RouteHandlerBuilder MapGetImpersonationGrantsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/impersonation/grants",
                static (
                    [AsParameters] GetImpersonationGrantsQuery query,
                    IMediator mediator,
                    CancellationToken ct) =>
                    HttpReply.Ok(mediator.Send(query, ct)))
                .RequirePermission(IdentityPermissions.Impersonation.View)
                .DescribeOperation(
                    "GetImpersonationGrants",
                    "List impersonation grants",
                    "Lists impersonation sessions scoped to what the caller can see. Tenant admins are limited to grants targeting their own tenant; root operators can filter by any tenant.")
                .Reports<IReadOnlyList<ImpersonationGrantDto>>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Impersonation.RevokeImpersonationGrant
{
    public static class RevokeImpersonationGrantEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record Body(string? Reason);

        internal static RouteHandlerBuilder MapRevokeImpersonationGrantEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/impersonation/grants/{id:guid}/revoke",
                static (Guid id, [FromBody] Body? body, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Ok(mediator.Send(new RevokeImpersonationGrantCommand(id, body?.Reason), ct)))
                .RequirePermission(IdentityPermissions.Impersonation.Revoke)
                .DescribeOperation(
                    "RevokeImpersonationGrant",
                    "Revoke an impersonation grant",
                    "Marks the grant as revoked. Subsequent requests carrying the impersonation token are rejected by the JWT validation hook within ~1 second (cache TTL).")
                .Reports<ImpersonationGrantDto>(200, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Impersonation.StartImpersonation
{
    public static class StartImpersonationEndpoint
    {
        internal static RouteHandlerBuilder MapStartImpersonationEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/impersonation/start",
                static async Task<Results<Ok<ImpersonationResponse>, ProblemHttpResult>> (
                    [FromBody] StartImpersonationCommand command,
                    [FromServices] IMediator mediator,
                    CancellationToken ct) =>
                    TypedResults.Ok(await mediator.Send(command, ct).ConfigureAwait(false)))
                .RequirePermission(IdentityPermissions.Users.Impersonate)
                .DescribeOperation(
                    "StartImpersonation",
                    "Start user impersonation",
                    "Issues a short-lived access token representing the target user. The token carries actor claims (act_sub, act_tenant) identifying the original caller. Platform operators (root tenant) may impersonate any user; tenant admins can only impersonate users within their own tenant. No refresh token is issued.")
                .Reports<ImpersonationResponse>(200, 401, 403, 404, 400);
    }
}
