using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Domain;

namespace GhaylStack.Modules.Billing.Features.v1.Invoices;

internal static class InvoiceMappings
{
    public static InvoiceDto ToDto(this Invoice invoice)
    {
        var lines = invoice.LineItems.Select(line => new InvoiceLineItemDto(
            line.Id, line.Kind, line.Resource, line.Description,
            line.Quantity, line.UnitPrice, line.Amount.Amount)).ToList();

        return new InvoiceDto(
            invoice.Id, invoice.TenantId, invoice.InvoiceNumber, invoice.PeriodYear, invoice.PeriodMonth,
            invoice.Currency, invoice.SubtotalAmount.Amount, invoice.Status, invoice.CreatedAtUtc,
            invoice.IssuedAtUtc, invoice.DueAtUtc, invoice.PaidAtUtc, invoice.VoidedAtUtc, invoice.Notes,
            lines, invoice.Purpose, invoice.PeriodStartUtc, invoice.PeriodEndUtc);
    }
}
