using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Billing.Contracts;

namespace GhaylStack.Modules.Billing.Domain;

public sealed class Invoice : AggregateRoot<Guid>
{
    private readonly List<InvoiceLineItem> _lineItems = [];
    private readonly IReadOnlyList<InvoiceLineItem> _lineItemView;

    private Invoice()
    {
        _lineItemView = _lineItems.AsReadOnly();
    }

    public string TenantId { get; private set; } = null!;
    public string InvoiceNumber { get; private set; } = null!;
    public int PeriodYear { get; private set; }
    public int PeriodMonth { get; private set; }
    public InvoicePurpose Purpose { get; private set; }
    public DateTime? PeriodStartUtc { get; private set; }
    public DateTime? PeriodEndUtc { get; private set; }
    public Money SubtotalAmount { get; private set; } = null!;
    public string Currency => SubtotalAmount.Currency;
    public IReadOnlyList<InvoiceLineItem> LineItems => _lineItemView;
    public InvoiceStatus Status { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? IssuedAtUtc { get; private set; }
    public DateTime? DueAtUtc { get; private set; }
    public DateTime? PaidAtUtc { get; private set; }
    public DateTime? VoidedAtUtc { get; private set; }
    public string? Notes { get; private set; }

    public static Invoice CreateDraft(
        string tenantId, string invoiceNumber, int periodYear, int periodMonth, string currency)
        => CreateDraft(tenantId, invoiceNumber, periodYear, periodMonth, currency, InvoicePurpose.Usage, null, null);

    public static Invoice CreateDraft(
        string tenantId, string invoiceNumber, int periodYear, int periodMonth, string currency,
        InvoicePurpose purpose, DateTime? periodStartUtc, DateTime? periodEndUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(invoiceNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        ArgumentOutOfRangeException.ThrowIfLessThan(periodYear, 2000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(periodYear, 2100);
        ArgumentOutOfRangeException.ThrowIfLessThan(periodMonth, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(periodMonth, 12);

        return new Invoice
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            InvoiceNumber = invoiceNumber,
            PeriodYear = periodYear,
            PeriodMonth = periodMonth,
            Purpose = purpose,
            PeriodStartUtc = AsUtc(periodStartUtc),
            PeriodEndUtc = AsUtc(periodEndUtc),
            SubtotalAmount = Money.Zero(currency),
            Status = InvoiceStatus.Draft,
            CreatedAtUtc = DateTime.UtcNow
        };
    }

    public static Invoice CreateTopupDraft(
        string tenantId, string invoiceNumber, int periodYear, int periodMonth, string currency,
        decimal amount, string lineItemDescription)
    {
        var invoice = CreateDraft(
            tenantId, invoiceNumber, periodYear, periodMonth, currency, InvoicePurpose.Topup, null, null);
        invoice.AddLineItem(InvoiceLineItemKind.Adjustment, lineItemDescription, 1m, amount);
        return invoice;
    }

    public InvoiceLineItem AddLineItem(InvoiceLineItemKind kind, string description, decimal quantity, decimal unitPrice)
    {
        RequireStatus(InvoiceStatus.Draft, "add a line item");
        var line = InvoiceLineItem.Create(Id, kind, description, quantity, unitPrice, Currency);

        // The factory rounds each line. Compute the new amount before changing the
        // navigation so a failed decimal addition leaves the draft intact.
        var next = SubtotalAmount.Add(line.Amount);
        _lineItems.Add(line);
        SubtotalAmount = next;
        return line;
    }

    public void Issue(DateTime? dueAtUtc = null)
    {
        RequireStatus(InvoiceStatus.Draft, "issue");
        var issued = DateTime.UtcNow;
        IssuedAtUtc = issued;
        DueAtUtc = AsUtc(dueAtUtc) ?? issued.AddDays(14);
        Status = InvoiceStatus.Issued;
    }

    public void MarkPaid()
    {
        if (Status == InvoiceStatus.Paid)
        {
            return;
        }

        RequireStatus(InvoiceStatus.Issued, "record payment");
        PaidAtUtc = DateTime.UtcNow;
        Status = InvoiceStatus.Paid;
    }

    public void Void(string? reason = null)
    {
        if (Status == InvoiceStatus.Void)
        {
            return;
        }

        if (Status is not (InvoiceStatus.Draft or InvoiceStatus.Issued))
        {
            throw new InvalidOperationException($"Cannot void an invoice in state {Status}. Expected Draft or Issued.");
        }

        if (!string.IsNullOrWhiteSpace(reason))
        {
            Notes = string.IsNullOrWhiteSpace(Notes) ? reason : $"{Notes}; Voided: {reason}";
        }

        VoidedAtUtc = DateTime.UtcNow;
        Status = InvoiceStatus.Void;
    }

    public void SetNotes(string? notes) => Notes = notes;

    private void RequireStatus(InvoiceStatus expected, string operation)
    {
        if (Status != expected)
        {
            throw new InvalidOperationException($"Cannot {operation} in state {Status}. Expected {expected}.");
        }
    }

    private static DateTime? AsUtc(DateTime? value)
        => value is { } clock ? DateTime.SpecifyKind(clock, DateTimeKind.Utc) : null;
}
