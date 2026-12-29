using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Billing.Contracts.Authorization;
using GhaylStack.Modules.Billing.Contracts.v1.Subscriptions;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Billing.Features.v1.Subscriptions.AssignSubscription
{
    public static class AssignSubscriptionEndpoint
    {
        internal static RouteHandlerBuilder MapAssignSubscriptionEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/subscriptions",
                static (AssignSubscriptionCommand command, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(command, ct)))
                .RequirePermission(BillingPermissions.Manage)
                .WithIdempotency()
                .DescribeOperation("AssignSubscription", "Assign a plan to a tenant");
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Subscriptions.GetSubscription
{
    public static class GetSubscriptionEndpoint
    {
        internal static RouteHandlerBuilder MapGetSubscriptionEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/subscriptions",
                static (string? tenantId, IMediator mediator, CancellationToken ct) =>
                    mediator.Send(new GetSubscriptionQuery(tenantId), ct))
                .RequirePermission(BillingPermissions.View)
                .DescribeOperation(
                    "GetSubscription",
                    "Get the active subscription for a tenant (admin) or the current tenant");

        internal static RouteHandlerBuilder MapGetMySubscriptionEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/subscriptions/me",
                static (IMediator mediator, CancellationToken ct) =>
                    mediator.Send(new GetSubscriptionQuery(TenantId: null), ct))
                .DescribeOperation("GetMySubscription", "Get the active subscription for the current tenant");
    }
}
