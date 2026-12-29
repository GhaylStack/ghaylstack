using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.Authorization;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.AdjustTenantValidity;
using GhaylStack.Modules.Multitenancy.Contracts.v1.ChangeTenantActivation;
using GhaylStack.Modules.Multitenancy.Contracts.v1.CreateTenant;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenantMigrations;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenantStatus;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenantTheme;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenants;
using GhaylStack.Modules.Multitenancy.Contracts.v1.RenewTenant;
using GhaylStack.Modules.Multitenancy.Contracts.v1.ResetTenantTheme;
using GhaylStack.Modules.Multitenancy.Contracts.v1.UpdateTenantTheme;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Multitenancy.Features.v1.AdjustTenantValidity
{
    public static class AdjustTenantValidityEndpoint
    {
        internal static RouteHandlerBuilder Map(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/{id}/adjust-validity",
                static async Task<Results<Ok<AdjustTenantValidityCommandResponse>, BadRequest>> (
                    string id,
                    AdjustTenantValidityCommand command,
                    IMediator dispatcher,
                    CancellationToken cancellationToken) =>
                {
                    if (!string.Equals(id, command.TenantId, StringComparison.Ordinal))
                    {
                        return TypedResults.BadRequest();
                    }
                    return TypedResults.Ok(await dispatcher.Send(command, cancellationToken).ConfigureAwait(false));
                })
                .RequirePermission(MultitenancyPermissions.Tenants.UpgradeSubscription)
                .DescribeOperation(
                    "AdjustTenantValidity",
                    "Adjust tenant validity (operator override)",
                    "Set a tenant's validity to an explicit date with no invoice or renewal event — for comps, support extensions, or immediate expiry.")
                .Reports<AdjustTenantValidityCommandResponse>(200, 400, 401, 403);
    }
}

namespace GhaylStack.Modules.Multitenancy.Features.v1.ChangeTenantActivation
{
    public static class ChangeTenantActivationEndpoint
    {
        public static RouteHandlerBuilder Map(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/{id}/activation",
                static async Task<Results<Ok<TenantLifecycleResultDto>, BadRequest>> (
                    [FromRoute] string id,
                    [FromBody] ChangeTenantActivationCommand command,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    if (!string.Equals(id, command.TenantId, StringComparison.Ordinal))
                    {
                        return TypedResults.BadRequest();
                    }
                    return TypedResults.Ok(await mediator.Send(command, cancellationToken).ConfigureAwait(false));
                })
                .RequirePermission(MultitenancyPermissions.Tenants.Update)
                .DescribeOperation(
                    "ChangeTenantActivation",
                    "Change tenant activation state",
                    "Activate or deactivate a tenant in a single endpoint.")
                .Reports<TenantLifecycleResultDto>(200, 400, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Multitenancy.Features.v1.CreateTenant
{
    public static class CreateTenantEndpoint
    {
        public static RouteHandlerBuilder Map(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/",
                static (
                    [FromBody] CreateTenantCommand command,
                    [FromServices] IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Created(mediator.Send(command, cancellationToken),
                        static item => $"/api/v1/multitenancy/tenants/{item.Id}"))
                .RequirePermission(MultitenancyPermissions.Tenants.Create)
                .WithIdempotency()
                .DescribeOperation("CreateTenant", "Create tenant", "Create a new tenant.")
                .Reports<CreateTenantCommandResponse>(201, 401, 403, 400);
    }
}

namespace GhaylStack.Modules.Multitenancy.Features.v1.GetMyTenantStatus
{
    public static class GetMyTenantStatusEndpoint
    {
        public static RouteHandlerBuilder Map(IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/me/status",
                static async Task<IResult> (
                    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
                    ITenantService tenantService,
                    CancellationToken cancellationToken) =>
                {
                    var tenantId = tenantAccessor.MultiTenantContext?.TenantInfo?.Id;
                    if (string.IsNullOrEmpty(tenantId))
                    {
                        return Results.Unauthorized();
                    }

                    return Results.Ok(await tenantService.GetStatusAsync(tenantId, cancellationToken).ConfigureAwait(false));
                })
                .RequireAuthorization()
                .DescribeOperation(
                    "GetMyTenantStatus",
                    "Get the calling tenant's status",
                    "Returns plan, validity, and expiry/grace state for the authenticated tenant — used by the tenant dashboard to show plan info and expiry warnings.")
                .Reports<TenantStatusDto>(200, 401);
    }
}

namespace GhaylStack.Modules.Multitenancy.Features.v1.GetTenantMigrations
{
    public static class TenantMigrationsEndpoint
    {
        public static RouteHandlerBuilder Map(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/migrations",
                static (IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new GetTenantMigrationsQuery(), cancellationToken)))
                .RequirePermission(MultitenancyPermissions.Tenants.View)
                .DescribeOperation(
                    "GetTenantMigrations",
                    "Get per-tenant migration status",
                    "Retrieve migration status for each tenant, including pending migrations and provider information.")
                .Reports<IReadOnlyCollection<TenantMigrationStatusDto>>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Multitenancy.Features.v1.GetTenantStatus
{
    public static class GetTenantStatusEndpoint
    {
        public static RouteHandlerBuilder Map(IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/{id}/status",
                static (string id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new GetTenantStatusQuery(id), cancellationToken)))
                .RequirePermission(MultitenancyPermissions.Tenants.View)
                .DescribeOperation(
                    "GetTenantStatus",
                    "Get tenant status",
                    "Retrieve status information for a tenant, including activation, validity, and basic metadata.")
                .Reports<TenantStatusDto>(200, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Multitenancy.Features.v1.GetTenantTheme
{
    public static class GetTenantThemeEndpoint
    {
        public static RouteHandlerBuilder Map(IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/theme",
                static (IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new GetTenantThemeQuery(), cancellationToken)))
                .RequirePermission(MultitenancyPermissions.Tenants.ViewTheme)
                .DescribeOperation(
                    "GetTenantTheme",
                    "Get current tenant theme",
                    "Retrieve the theme settings for the current tenant, including colors, typography, and brand assets.")
                .Reports<TenantThemeDto>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Multitenancy.Features.v1.GetTenants
{
    public static class GetTenantsEndpoint
    {
        public static RouteHandlerBuilder Map(IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/",
                static (
                    [AsParameters] GetTenantsQuery query,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(query, cancellationToken)))
                .RequirePermission(MultitenancyPermissions.Tenants.View)
                .DescribeOperation(
                    "ListTenants",
                    "List tenants",
                    "Retrieve tenants for the current environment with pagination and optional sorting.")
                .Reports<PagedResponse<TenantDto>>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Multitenancy.Features.v1.RenewTenant
{
    public static class RenewTenantEndpoint
    {
        internal static RouteHandlerBuilder Map(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/{id}/renew",
                static async Task<Results<Ok<RenewTenantCommandResponse>, BadRequest>> (
                    string id,
                    RenewTenantCommand command,
                    IMediator dispatcher,
                    CancellationToken cancellationToken) =>
                {
                    if (!string.Equals(id, command.TenantId, StringComparison.Ordinal))
                    {
                        return TypedResults.BadRequest();
                    }
                    return TypedResults.Ok(await dispatcher.Send(command, cancellationToken).ConfigureAwait(false));
                })
                .RequirePermission(MultitenancyPermissions.Tenants.UpgradeSubscription)
                .DescribeOperation(
                    "RenewTenant",
                    "Renew tenant subscription",
                    "Extend a tenant's validity by one plan term, optionally switching plans, and issue the term invoice.")
                .Reports<RenewTenantCommandResponse>(200, 400, 401, 403);
    }
}

namespace GhaylStack.Modules.Multitenancy.Features.v1.ResetTenantTheme
{
    public static class ResetTenantThemeEndpoint
    {
        public static RouteHandlerBuilder Map(IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/theme/reset",
                static (IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.NoContent(mediator.Send(new ResetTenantThemeCommand(), cancellationToken)))
                .RequirePermission(MultitenancyPermissions.Tenants.UpdateTheme)
                .DescribeOperation(
                    "ResetTenantTheme",
                    "Reset tenant theme to defaults",
                    "Reset the theme settings for the current tenant to the default values.")
                .Reports(204, 401, 403);
    }
}

namespace GhaylStack.Modules.Multitenancy.Features.v1.UpdateTenantTheme
{
    public static class UpdateTenantThemeEndpoint
    {
        public static RouteHandlerBuilder Map(IEndpointRouteBuilder endpoints) =>
            endpoints.MapPut("/theme",
                static (TenantThemeDto theme, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.NoContent(mediator.Send(new UpdateTenantThemeCommand(theme), cancellationToken)))
                .RequirePermission(MultitenancyPermissions.Tenants.UpdateTheme)
                .DescribeOperation(
                    "UpdateTenantTheme",
                    "Update current tenant theme",
                    "Update the theme settings for the current tenant, including colors, typography, and layout.")
                .Reports(204, 400, 401, 403);
    }
}
