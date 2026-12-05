using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Tokens.TokenGeneration;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Localization;
using System.ComponentModel;

namespace GhaylStack.Modules.Identity.Features.v1.Tokens.TokenGeneration;

public static class GenerateTokenEndpoint
{
    /// <summary>
    /// Header used by clients to identify which app shell is requesting the token.
    /// SuperAdmin (root tenant) accounts are restricted to the admin app — submitting
    /// "dashboard" with tenant=root yields a 403 instead of a useful token. This is a
    /// belt-and-braces check; the dashboard client also rejects root-tenant tokens
    /// locally for a cleaner UX.
    /// </summary>
    public const string AppHeader = "X-Ghayl-App";
    public const string LegacyAppHeader = "X-FSH-App";
    public const string AppAdmin = "admin";
    public const string AppDashboard = "dashboard";

    public static RouteHandlerBuilder MapGenerateTokenEndpoint(this IEndpointRouteBuilder endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        return endpoint.MapPost("/token/issue",
            [AllowAnonymous] async Task<Results<Ok<TokenResponse>, UnauthorizedHttpResult, ProblemHttpResult>>
            ([FromBody] GenerateTokenCommand command,
            [DefaultValue("root")][FromHeader] string tenant,
            [FromHeader(Name = AppHeader)] string? app,
            [FromHeader(Name = LegacyAppHeader)] string? legacyApp,
            [FromServices] IMediator mediator,
            [FromServices] IStringLocalizer<SharedResources> localizer,
            CancellationToken ct) =>
            {
                // Treat contradictory old/new client hints as invalid before issuing credentials.
                if (HeadersConflict(app, legacyApp))
                {
                    return TypedResults.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: localizer["Error.BadRequest"]);
                }

                if (IsRootViaDashboard(tenant, string.IsNullOrWhiteSpace(app) ? legacyApp : app))
                {
                    return TypedResults.Problem(
                        statusCode: StatusCodes.Status403Forbidden,
                        title: localizer["Error.AppBoundary"],
                        detail: localizer["Error.AppBoundary.Detail"]);
                }

                var token = await mediator.Send(command, ct);
                return token is null
                    ? TypedResults.Unauthorized()
                    : TypedResults.Ok(token);
            })
            .WithName("IssueJwtTokens")
            .WithSummary("Issue JWT access and refresh tokens")
            .WithDescription("Submit credentials to receive a JWT access token and a refresh token. Provide the 'tenant' header to select the tenant context (defaults to 'root'). The 'X-Ghayl-App' header (admin|dashboard) is used to enforce the SuperAdmin / dashboard boundary.")
            .Produces<TokenResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status500InternalServerError);
    }

    internal static bool HeadersConflict(string? modern, string? legacy)
    {
        return !string.IsNullOrWhiteSpace(modern)
            && !string.IsNullOrWhiteSpace(legacy)
            && !string.Equals(modern.Trim(), legacy.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsRootViaDashboard(string tenant, string? app)
    {
        return string.Equals(tenant, MultitenancyConstants.Root.Id, StringComparison.OrdinalIgnoreCase)
            && string.Equals(app?.Trim(), AppDashboard, StringComparison.OrdinalIgnoreCase);
    }
}
