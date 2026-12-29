using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Billing.Contracts.Authorization;
using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Contracts.v1.Usage;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Billing.Features.v1.Usage.CaptureUsageSnapshots
{
    public static class CaptureUsageSnapshotsEndpoint
    {
        internal static RouteHandlerBuilder MapCaptureUsageSnapshotsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/usage/snapshots/capture",
                static (CaptureUsageSnapshotsCommand command, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(command, ct)))
                .RequirePermission(BillingPermissions.Manage)
                .WithIdempotency()
                .DescribeOperation(
                    "CaptureUsageSnapshots",
                    "Manually capture usage snapshots for a tenant + period",
                    "Ops endpoint wrapping IUsageReporter.CaptureForPeriodAsync. Idempotent: re-running for the same (tenant, period) returns existing snapshots unchanged. Used for retroactive billing, debugging, and re-runs after fixes.")
                .Reports<IReadOnlyList<UsageSnapshotDto>>(200, 400, 401, 403);
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Usage.GetUsageSnapshots
{
    public static class GetUsageSnapshotsEndpoint
    {
        internal static RouteHandlerBuilder MapGetUsageSnapshotsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/usage",
                static (
                    string? tenantId,
                    int? periodYear,
                    int? periodMonth,
                    IMediator mediator,
                    CancellationToken ct) =>
                {
                    var message = new GetUsageSnapshotsQuery(tenantId, periodYear, periodMonth);
                    return mediator.Send(message, ct);
                })
                .RequirePermission(BillingPermissions.View)
                .DescribeOperation("GetUsageSnapshots", "List captured usage snapshots");
    }
}
