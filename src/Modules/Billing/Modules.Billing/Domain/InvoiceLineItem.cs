using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Billing.Contracts;

namespace GhaylStack.Modules.Billing.Domain;

public sealed class InvoiceLineItem : BaseEntity<Guid>
{
    private InvoiceLineItem() { }

    public Guid InvoiceId { get; private set; }
    public InvoiceLineItemKind Kind { get; private set; }
    public QuotaResource? Resource { get; private set; }
    public string Description { get; private set; } = null!;
    public decimal Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public Money Amount { get; private set; } = null!;

    internal static InvoiceLineItem Create(
        Guid invoiceId,
        InvoiceLineItemKind kind,
        string description,
        decimal quantity,
        decimal unitPrice,
        string currency)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        ArgumentOutOfRangeException.ThrowIfNegative(quantity);
        ArgumentOutOfRangeException.ThrowIfNegative(unitPrice);

        // Rates can be finer than the currency. Round only the extended price.
        var extended = new Money(quantity * unitPrice, currency);
        return new InvoiceLineItem
        {
            Id = Guid.CreateVersion7(),
            InvoiceId = invoiceId,
            Description = description,
            Kind = kind,
            Quantity = quantity,
            UnitPrice = unitPrice,
            Amount = extended.Round(Money.FractionDigits(extended.Currency))
        };
    }

    internal void AttachResource(QuotaResource resource) => Resource = resource;
}
