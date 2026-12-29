using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Contracts.Authorization;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using System.Diagnostics.CodeAnalysis;

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.ApproveTopupRequest
{
    public static class ApproveTopupRequestEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record ApproveTopupRequestBody(string? Note);

        internal static RouteHandlerBuilder MapApproveTopupRequestEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/wallet/topup-requests/{id:guid}/approve",
                static (Guid id, ApproveTopupRequestBody? body, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new ApproveTopupRequestCommand(id, body?.Note), ct)))
                .RequirePermission(BillingPermissions.Manage)
                .WithIdempotency()
                .DescribeOperation("ApproveTopupRequest", "Approve a pending top-up request and issue the invoice");
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.CreateTopupRequest
{
    public static class CreateTopupRequestEndpoint
    {
        internal static RouteHandlerBuilder MapCreateTopupRequestEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/wallet/topup-requests",
                static (CreateTopupRequestCommand command, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(command, ct)))
                .RequirePermission(BillingPermissions.View)
                .WithIdempotency()
                .DescribeOperation("CreateTopupRequest", "Submit a wallet top-up request for the current tenant");
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.GetMyTopupRequests
{
    public static class GetMyTopupRequestsEndpoint
    {
        internal static RouteHandlerBuilder MapGetMyTopupRequestsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/wallet/topup-requests/me",
                static (
                    TopupRequestStatus? status,
                    int pageNumber,
                    int pageSize,
                    IMediator mediator,
                    CancellationToken ct) =>
                {
                    var message = new GetMyTopupRequestsQuery(
                        status,
                        BillingPage.Number(pageNumber),
                        BillingPage.Size(pageSize));
                    return mediator.Send(message, ct);
                })
                .RequirePermission(BillingPermissions.View)
                .DescribeOperation("GetMyTopupRequests", "List top-up requests for the current tenant");
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.GetMyWallet
{
    public static class GetMyWalletEndpoint
    {
        internal static RouteHandlerBuilder MapGetMyWalletEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/wallet/me",
                static (IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new GetMyWalletQuery(), ct)))
                .RequirePermission(BillingPermissions.View)
                .DescribeOperation("GetMyWallet", "Get the wallet for the current tenant");
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.GetTopupRequests
{
    public static class GetTopupRequestsEndpoint
    {
        internal static RouteHandlerBuilder MapGetTopupRequestsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/wallet/topup-requests",
                static (
                    string? tenantId,
                    TopupRequestStatus? status,
                    int pageNumber,
                    int pageSize,
                    IMediator mediator,
                    CancellationToken ct) =>
                {
                    var message = new GetTopupRequestsQuery(
                        tenantId,
                        status,
                        BillingPage.Number(pageNumber),
                        BillingPage.Size(pageSize));
                    return mediator.Send(message, ct);
                })
                .RequirePermission(BillingPermissions.View)
                .DescribeOperation("GetTopupRequests", "List top-up requests across all tenants (operator admin)");
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.RejectTopupRequest
{
    public static class RejectTopupRequestEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record RejectTopupRequestBody(string? Reason);

        internal static RouteHandlerBuilder MapRejectTopupRequestEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/wallet/topup-requests/{id:guid}/reject",
                static (Guid id, RejectTopupRequestBody? body, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new RejectTopupRequestCommand(id, body?.Reason), ct)))
                .RequirePermission(BillingPermissions.Manage)
                .WithIdempotency()
                .DescribeOperation("RejectTopupRequest", "Reject a pending top-up request");
    }
}
