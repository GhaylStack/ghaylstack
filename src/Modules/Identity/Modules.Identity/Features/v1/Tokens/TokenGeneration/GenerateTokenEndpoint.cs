using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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

    private const string TenantHeader = "tenant";
    private const string RootTenant = "root";

    public static RouteHandlerBuilder MapGenerateTokenEndpoint(this IEndpointRouteBuilder endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ValidateConfiguration(endpoint.ServiceProvider.GetService<IConfiguration>());

        return endpoint.MapPost("/token/issue", IssueAsync)
            .WithName("IssueJwtTokens")
            .WithSummary("Issue access and refresh tokens")
            .WithDescription(
                "Authenticate with the selected tenant and a second factor when required. " +
                "The optional X-Ghayl-App header identifies the client. The dashboard cannot sign in to the root tenant.")
            .AllowAnonymous()
            .Produces<TokenResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    private static async Task<IResult> IssueAsync(
        [FromBody] GenerateTokenCommand command,
        [FromHeader(Name = TenantHeader), DefaultValue(RootTenant)] string tenant,
        [FromHeader(Name = GhaylAppHeader)] string? app,
        [FromServices] IMediator mediator,
        [FromServices] IStringLocalizer<SharedResources> localizer,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Binding to a string can hide empty members of a repeated header.
        var headers = context.Request.Headers;
        if (headers[TenantHeader].Count != 1 ||
            string.IsNullOrWhiteSpace(tenant) ||
            tenant.Contains(',', StringComparison.Ordinal) ||
            headers[GhaylAppHeader].Count > 1 ||
            app?.Contains(',', StringComparison.Ordinal) == true ||
            headers.Keys.Any(IsAlternateHint))
        {
            return Results.Problem(
                title: localizer["Error.BadRequest"].Value,
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (string.Equals(app?.Trim(), AppDashboard, StringComparison.OrdinalIgnoreCase) &&
            (IsRoot(tenant) || IsRoot(context.RequestServices
                .GetService<IMultiTenantContextAccessor<AppTenantInfo>>()?.MultiTenantContext?.TenantInfo?.Id)))
        {
            return Results.Problem(
                title: localizer["Error.AppBoundary"].Value,
                detail: localizer["Error.AppBoundary.Detail"].Value,
                statusCode: StatusCodes.Status403Forbidden);
        }

        var response = await mediator.Send(command, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return response is null ? Results.Unauthorized() : Results.Ok(response);
    }

    private static bool IsRoot(string? tenantId) =>
        string.Equals(tenantId?.Trim(), RootTenant, StringComparison.OrdinalIgnoreCase);

    private static bool IsAlternateHint(string name) =>
        name.StartsWith("X-", StringComparison.OrdinalIgnoreCase) &&
        name.EndsWith("-App", StringComparison.OrdinalIgnoreCase) &&
        !name.Equals(GhaylAppHeader, StringComparison.OrdinalIgnoreCase);

    private static void ValidateConfiguration(IConfiguration? configuration)
    {
        if (configuration is null)
        {
            return;
        }

        var compatibility = configuration.GetSection("Identity:Compatibility:AppHintHeader");
        if (HasEntry(configuration, compatibility) || compatibility.GetChildren().Any() ||
            (bool.TryParse(configuration["CorsOptions:AllowAll"], out var allowAll) && allowAll))
        {
            throw new InvalidOperationException("Token issuance requires a fixed application header and restricted CORS.");
        }

        var section = configuration.GetSection("CorsOptions:AllowedHeaders");
        if (HasEntry(configuration, section))
        {
            throw InvalidHeaderList();
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in section.GetChildren())
        {
            var name = entry.Value;
            if (!int.TryParse(entry.Key, NumberStyles.None, CultureInfo.InvariantCulture, out _) ||
                string.IsNullOrWhiteSpace(name) ||
                !name.Equals(name.Trim(), StringComparison.Ordinal) ||
                name == "*" ||
                IsAlternateHint(name) ||
                !names.Add(name) ||
                entry.GetChildren().Any())
            {
                throw InvalidHeaderList();
            }
        }

        if (names.Count > 0 && !names.Contains(GhaylAppHeader))
        {
            throw InvalidHeaderList();
        }
    }

    private static InvalidOperationException InvalidHeaderList() =>
        new("The CORS header list must contain unique, unpadded names and exactly one X-Ghayl-App application hint.");

    private static bool HasEntry(IConfiguration configuration, IConfigurationSection section)
    {
        // Empty JSON objects and arrays can leave only a null entry in the provider.
        return section.Value is not null ||
            (configuration is IConfigurationRoot root &&
                root.Providers.Any(provider => provider.TryGet(section.Path, out _)));
    }
}
