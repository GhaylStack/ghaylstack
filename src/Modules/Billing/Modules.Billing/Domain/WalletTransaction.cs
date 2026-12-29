using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Billing.Contracts;

namespace GhaylStack.Modules.Billing.Domain;

public sealed class WalletTransaction : BaseEntity<Guid>
{
    private WalletTransaction() { }

    public Guid WalletId { get; private set; }
    public string TenantId { get; private set; } = null!;
    public Money Amount { get; private set; } = null!;
    public WalletTransactionKind Kind { get; private set; }
    public string Description { get; private set; } = null!;
    public string? ReferenceId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    internal static WalletTransaction Create(
        Guid walletId, string tenantId, Money amount, WalletTransactionKind kind, string description, string? referenceId)
    {
        return new WalletTransaction
        {
            Id = Guid.CreateVersion7(),
            WalletId = walletId,
            TenantId = tenantId,
            Amount = amount,
            Kind = kind,
            Description = description,
            ReferenceId = referenceId,
            CreatedAtUtc = DateTime.UtcNow
        };
    }
}
