using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Contracts.Authorization;
using GhaylStack.Modules.Billing.Contracts.v1.Invoices;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using System.Diagnostics.CodeAnalysis;

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.GenerateInvoices
{
    public static class GenerateInvoicesEndpoint
    {
        internal static RouteHandlerBuilder MapGenerateInvoicesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/invoices/generate",
                static async Task<IResult> (
                    GenerateInvoicesCommand command,
                    IMediator mediator,
                    CancellationToken ct) =>
                {
                    var value = await mediator.Send(command, ct).ConfigureAwait(false);
                    return Results.Ok(new { generated = value });
                })
                .RequirePermission(BillingPermissions.Manage)
                .WithIdempotency()
                .DescribeOperation("GenerateInvoices", "Manually trigger invoice generation for a period");
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.GetInvoiceById
{
    public static class GetInvoiceByIdEndpoint
    {
        internal static RouteHandlerBuilder MapGetInvoiceByIdEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/invoices/{invoiceId:guid}",
                static (Guid invoiceId, IMediator mediator, CancellationToken ct) =>
                    mediator.Send(new GetInvoiceByIdQuery(invoiceId), ct))
                .RequirePermission(BillingPermissions.View)
                .DescribeOperation("GetInvoiceById", "Get a single invoice by id");
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.GetInvoicePdf
{
    public static class GetInvoicePdfEndpoint
    {
        internal static RouteHandlerBuilder MapGetInvoicePdfEndpoint(this IEndpointRouteBuilder endpoints)
        {
            const string PdfMediaType = "application/pdf";

            var download = endpoints.MapGet("/invoices/{invoiceId:guid}/pdf", DownloadAsync);
            download.RequirePermission(BillingPermissions.View);
            download.DescribeOperation("GetInvoicePdf", "Download an invoice as a PDF");
            return download.Produces(200, contentType: PdfMediaType).Reports(404);

            static async Task<IResult> DownloadAsync(Guid invoiceId, IMediator mediator, CancellationToken ct)
            {
                var (content, fileName) = await mediator.Send(new GetInvoicePdfQuery(invoiceId), ct);
                return Results.File(content, contentType: PdfMediaType, fileDownloadName: fileName);
            }
        }
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.GetInvoices
{
    public static class GetInvoicesEndpoint
    {
        internal static RouteHandlerBuilder MapGetInvoicesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/invoices",
                static (
                    string? tenantId,
                    InvoiceStatus? status,
                    int? periodYear,
                    int? periodMonth,
                    int pageNumber,
                    int pageSize,
                    IMediator mediator,
                    CancellationToken ct) =>
                {
                    var message = new GetInvoicesQuery(
                        tenantId,
                        status,
                        periodYear,
                        periodMonth,
                        BillingPage.Number(pageNumber),
                        BillingPage.Size(pageSize));
                    return mediator.Send(message, ct);
                })
                .RequirePermission(BillingPermissions.View)
                .DescribeOperation("GetInvoices", "List invoices across all tenants (admin)");
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.GetMyInvoices
{
    public static class GetMyInvoicesEndpoint
    {
        internal static RouteHandlerBuilder MapGetMyInvoicesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/invoices/me",
                static (
                    InvoiceStatus? status,
                    int? periodYear,
                    int? periodMonth,
                    int pageNumber,
                    int pageSize,
                    IMediator mediator,
                    CancellationToken ct) =>
                {
                    var message = new GetMyInvoicesQuery(
                        status,
                        periodYear,
                        periodMonth,
                        BillingPage.Number(pageNumber),
                        BillingPage.Size(pageSize));
                    return mediator.Send(message, ct);
                })
                .DescribeOperation("GetMyInvoices", "List invoices for the current tenant");
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.IssueInvoice
{
    public static class IssueInvoiceEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record IssueInvoiceBody(DateTime? DueAtUtc);

        internal static RouteHandlerBuilder MapIssueInvoiceEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/invoices/{invoiceId:guid}/issue",
                static (Guid invoiceId, IssueInvoiceBody? body, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new IssueInvoiceCommand(invoiceId, body?.DueAtUtc), ct)))
                .RequirePermission(BillingPermissions.Manage)
                .WithIdempotency()
                .DescribeOperation("IssueInvoice", "Issue a draft invoice");
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.MarkInvoicePaid
{
    public static class MarkInvoicePaidEndpoint
    {
        internal static RouteHandlerBuilder MapMarkInvoicePaidEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/invoices/{invoiceId:guid}/pay",
                static (Guid invoiceId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new MarkInvoicePaidCommand(invoiceId), ct)))
                .RequirePermission(BillingPermissions.Manage)
                .WithIdempotency()
                .DescribeOperation("MarkInvoicePaid", "Mark an issued invoice as paid (manual, no payment processor)");
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.VoidInvoice
{
    public static class VoidInvoiceEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record VoidInvoiceBody(string? Reason);

        internal static RouteHandlerBuilder MapVoidInvoiceEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/invoices/{invoiceId:guid}/void",
                static (Guid invoiceId, VoidInvoiceBody? body, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new VoidInvoiceCommand(invoiceId, body?.Reason), ct)))
                .RequirePermission(BillingPermissions.Manage)
                .DescribeOperation("VoidInvoice", "Void an invoice");
    }
}
