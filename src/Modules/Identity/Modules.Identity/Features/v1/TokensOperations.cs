using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Identity.Contracts.v1.Tokens.RefreshToken;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Identity.Features.v1.Tokens.RefreshToken
{
    public static class RefreshTokenEndpoint
    {
        public static RouteHandlerBuilder MapRefreshTokenEndpoint(this IEndpointRouteBuilder endpoint) =>
            endpoint.MapPost("/token/refresh",
                [AllowAnonymous] static async Task<Results<Ok<RefreshTokenCommandResponse>, UnauthorizedHttpResult, ProblemHttpResult>> (
                    [FromBody] RefreshTokenCommand command,
                    [FromHeader] string tenant,
                    [FromServices] IMediator mediator,
                    CancellationToken ct) =>
                    TypedResults.Ok(await mediator.Send(command, ct).ConfigureAwait(false)))
                .DescribeOperation(
                    "RefreshJwtTokens",
                    "Refresh JWT access and refresh tokens",
                    "Use a valid (possibly expired) access token together with a valid refresh token to obtain a new access token and a rotated refresh token.")
                .Reports<RefreshTokenCommandResponse>(200, 401, 400, 500);
    }
}
