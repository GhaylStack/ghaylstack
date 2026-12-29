using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Billing.Contracts.Authorization;
using GhaylStack.Modules.Billing.Contracts.v1.Plans;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Billing.Features.v1.Plans.CreatePlan
{
    public static class CreatePlanEndpoint
    {
        internal static RouteHandlerBuilder MapCreatePlanEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/plans",
                static (CreatePlanCommand command, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(command, ct)))
                .RequirePermission(BillingPermissions.Manage)
                .WithIdempotency()
                .DescribeOperation("CreateBillingPlan", "Create a new billing plan");
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Plans.GetPlans
{
    public static class GetPlansEndpoint
    {
        internal static RouteHandlerBuilder MapGetPlansEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/plans",
                static (bool includeInactive, IMediator mediator, CancellationToken ct) =>
                    mediator.Send(new GetPlansQuery(includeInactive), ct))
                .RequirePermission(BillingPermissions.View)
                .DescribeOperation("GetBillingPlans", "List billing plans");
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Plans.UpdatePlan
{
    public static class UpdatePlanEndpoint
    {
        internal static RouteHandlerBuilder MapUpdatePlanEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPut("/plans/{planId:guid}",
                static (Guid planId, UpdatePlanCommand body, IMediator mediator, CancellationToken ct) =>
                {
                    ArgumentNullException.ThrowIfNull(body);
                    return HttpReply.Value(mediator.Send(body with { PlanId = planId }, ct));
                })
                .RequirePermission(BillingPermissions.Manage)
                .DescribeOperation("UpdateBillingPlan", "Update a billing plan");
    }
}
