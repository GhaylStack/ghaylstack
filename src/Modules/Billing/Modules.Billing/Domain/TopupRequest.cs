using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Billing.Contracts;

namespace GhaylStack.Modules.Billing.Domain;

public sealed class TopupRequest : AggregateRoot<Guid>
{
    private TopupRequest() { }

    public string TenantId { get; private set; } = null!;
    public Money Amount { get; private set; } = null!;
    public string? Note { get; private set; }
    public string? RequestedBy { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public TopupRequestStatus Status { get; private set; }

    public Guid? InvoiceId { get; private set; }
    public string? DecisionNote { get; private set; }
    public DateTime? DecidedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }

    public static TopupRequest Create(
        string tenantId, decimal amount, string currency, string? note, string? requestedBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount);
        var denomination = string.IsNullOrWhiteSpace(currency) ? Money.DefaultCurrency : currency;
        return new TopupRequest
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            Status = TopupRequestStatus.Pending,
            Amount = new Money(amount, denomination),
            RequestedBy = requestedBy,
            Note = note,
            CreatedAtUtc = DateTime.UtcNow
        };
    }

    public void Reject(string? reason) => Decide(TopupRequestStatus.Rejected, null, reason);

    public void MarkInvoiced(Guid invoiceId, string? note) =>
        Decide(TopupRequestStatus.Invoiced, invoiceId, note);

    public void MarkCompleted()
    {
        if (Status != TopupRequestStatus.Invoiced)
        {
            throw new InvalidOperationException("Only an invoiced request can be completed.");
        }

        Status = TopupRequestStatus.Completed;
        CompletedAtUtc = DateTime.UtcNow;
    }

    private void Decide(TopupRequestStatus decision, Guid? invoiceId, string? note)
    {
        if (Status != TopupRequestStatus.Pending)
        {
            throw new InvalidOperationException("A decision requires a pending top-up request.");
        }

        InvoiceId = invoiceId;
        DecisionNote = note;
        DecidedAtUtc = DateTime.UtcNow;
        Status = decision;
    }
}
