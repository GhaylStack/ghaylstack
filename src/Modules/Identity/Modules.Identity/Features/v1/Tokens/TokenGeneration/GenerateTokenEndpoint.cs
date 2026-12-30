using System.ComponentModel;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Tokens.TokenGeneration;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Tokens.TokenGeneration;

public static class GenerateTokenEndpoint
{
    public const string GhaylAppHeader = "X-Ghayl-App";
    public const string AppHeader = GhaylAppHeader;
    public const string AppAdmin = "admin";
    public const string AppDashboard = "dashboard";

    public static RouteHandlerBuilder MapGenerateTokenEndpoint(this IEndpointRouteBuilder endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        var extraHeader = CompatibilityHeader(endpoint.ServiceProvider.GetService<IConfiguration>());

        return endpoint.MapPost("/token/issue", IssueAsync)
            .WithName("IssueJwtTokens")
            .WithSummary("Issue JWT access and refresh tokens")
            .WithDescription("Supply credentials and the tenant header. X-Ghayl-App may identify the admin or dashboard client. Conflicting hints return 400. The root tenant cannot sign in through the dashboard (403).")
            .AllowAnonymous()
            .Produces<TokenResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        async Task<IResult> IssueAsync(
            [FromBody] GenerateTokenCommand command,
            [FromHeader(Name = MultitenancyConstants.Identifier), DefaultValue(MultitenancyConstants.Root.Id)] string tenant,
            [FromHeader(Name = GhaylAppHeader)] string? app,
            [FromServices] IMediator mediator,
            [FromServices] IStringLocalizer<SharedResources> text,
            HttpContext context,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hints = context.Request.Headers;
            string? secondary = extraHeader is null ? null : hints[extraHeader].ToString();
            if (hints[MultitenancyConstants.Identifier].Count != 1 || string.IsNullOrWhiteSpace(tenant)
                || tenant.Contains(',', StringComparison.Ordinal)
                || hints[GhaylAppHeader].Count > 1 || HasAmbiguousApp(app, secondary))
            {
                return Results.Problem(title: text["Error.BadRequest"], statusCode: StatusCodes.Status400BadRequest);
            }

            var client = string.IsNullOrWhiteSpace(app) ? secondary : app;
            var activeTenant = context.RequestServices.GetService<IMultiTenantContextAccessor<AppTenantInfo>>()
                ?.MultiTenantContext?.TenantInfo?.Id;
            if (IsRootViaDashboard(tenant, client) || (activeTenant is not null && IsRootViaDashboard(activeTenant, client)))
            {
                return Results.Problem(
                    title: text["Error.AppBoundary"],
                    detail: text["Error.AppBoundary.Detail"],
                    statusCode: StatusCodes.Status403Forbidden);
            }

            var response = await mediator.Send(command, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return response is null ? Results.Unauthorized() : Results.Ok(response);
        }
    }

    internal static bool HasAmbiguousApp(string? modern, string? legacy) =>
        modern?.Contains(',', StringComparison.Ordinal) == true || legacy?.Contains(',', StringComparison.Ordinal) == true ||
        (!string.IsNullOrWhiteSpace(modern) && !string.IsNullOrWhiteSpace(legacy)
            && !string.Equals(modern.Trim(), legacy.Trim(), StringComparison.OrdinalIgnoreCase));

    internal static bool IsRootViaDashboard(string tenant, string? app) =>
        string.Equals(app?.Trim(), AppDashboard, StringComparison.OrdinalIgnoreCase)
        && string.Equals(tenant.Trim(), MultitenancyConstants.Root.Id, StringComparison.OrdinalIgnoreCase);

    internal static string? CompatibilityHeader(IConfiguration? configuration)
    {
        const string key = "Identity:Compatibility:AppHintHeader";
        if (configuration is null)
        {
            return null;
        }

        // Older installations declared both client hints in their CORS allowlist. Resolve that
        // single secondary name once, never from incoming header names or their values.
        var allowed = configuration.GetSection("CorsOptions:AllowedHeaders").GetChildren()
            .Select(item => item.Value).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = configuration[key];
        if (name is null && allowed.Contains(GhaylAppHeader))
        {
            foreach (var candidate in allowed)
            {
                if (candidate.Equals(GhaylAppHeader, StringComparison.OrdinalIgnoreCase) ||
                    !candidate.StartsWith("X-", StringComparison.OrdinalIgnoreCase) ||
                    !candidate.EndsWith("-App", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (name is not null)
                {
                    throw new InvalidOperationException(key);
                }

                name = candidate;
            }
        }

        if (name is null)
        {
            return null;
        }

        if (name.Length is < 7 or > 128 || !name.StartsWith("X-", StringComparison.OrdinalIgnoreCase)
            || !name.EndsWith("-App", StringComparison.OrdinalIgnoreCase)
            || name.Equals(GhaylAppHeader, StringComparison.OrdinalIgnoreCase)
            || name.Contains("--", StringComparison.Ordinal)
            || (allowed.Count != 0 && !configuration.GetValue<bool>("CorsOptions:AllowAll") && !allowed.Contains(name))
            || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
        {
            throw new InvalidOperationException(key);
        }

        return name;
    }
}
