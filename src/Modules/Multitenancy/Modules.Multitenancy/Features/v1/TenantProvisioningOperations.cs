using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Multitenancy.Contracts.Authorization;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.TenantProvisioning;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Multitenancy.Features.v1.TenantProvisioning.GetTenantProvisioningStatus
{
    public static class GetTenantProvisioningStatusEndpoint
    {
        public static RouteHandlerBuilder Map(IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/{tenantId}/provisioning",
                static (
                    [FromRoute] string tenantId,
                    [FromServices] IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new GetTenantProvisioningStatusQuery(tenantId), cancellationToken)))
                .RequirePermission(MultitenancyPermissions.Tenants.View)
                .DescribeOperation(
                    "GetTenantProvisioningStatus",
                    "Get tenant provisioning status",
                    "Get latest provisioning status for a tenant.")
                .Reports<TenantProvisioningStatusDto>(200, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Multitenancy.Features.v1.TenantProvisioning.RetryTenantProvisioning
{
    public static class RetryTenantProvisioningEndpoint
    {
        public static RouteHandlerBuilder Map(IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/{tenantId}/provisioning/retry",
                static (
                    [FromRoute] string tenantId,
                    [FromServices] IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new RetryTenantProvisioningCommand(tenantId), cancellationToken)))
                .RequirePermission(MultitenancyPermissions.Tenants.Update)
                .DescribeOperation(
                    "RetryTenantProvisioning",
                    "Retry tenant provisioning",
                    "Retry the provisioning workflow for a tenant.")
                .Reports<TenantProvisioningStatusDto>(200, 401, 403, 404);
    }
}
