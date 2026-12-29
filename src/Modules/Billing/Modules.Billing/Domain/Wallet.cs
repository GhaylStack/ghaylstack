using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Billing.Contracts;

namespace GhaylStack.Modules.Billing.Domain;

public sealed class Wallet : AggregateRoot<Guid>
{
    private readonly List<WalletTransaction> _transactions = [];

    private Wallet() { }

    public string TenantId { get; private set; } = null!;
    public Money Balance { get; private set; } = null!;
    public string Currency => Balance.Currency;
    public WalletStatus Status { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }

    public IReadOnlyList<WalletTransaction> Transactions => _transactions.AsReadOnly();

    public static Wallet Create(string tenantId, string currency)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        var denomination = string.IsNullOrWhiteSpace(currency) ? Money.DefaultCurrency : currency;
        return new Wallet
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            Balance = Money.Zero(denomination),
            CreatedAtUtc = DateTime.UtcNow,
            Status = WalletStatus.Active
        };
    }

    public WalletTransaction Credit(Money amount, WalletTransactionKind kind, string description, string? referenceId) =>
        Post(amount, kind, description, referenceId, debit: false);

    public WalletTransaction Debit(Money amount, WalletTransactionKind kind, string description, string? referenceId) =>
        Post(amount, kind, description, referenceId, debit: true);

    private WalletTransaction Post(
        Money amount, WalletTransactionKind kind, string description, string? referenceId, bool debit)
    {
        ArgumentNullException.ThrowIfNull(amount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(amount.Amount);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        if (description.Length > 256)
        {
            throw new ArgumentException("The transaction description exceeds 256 characters.", nameof(description));
        }

        if (referenceId is { Length: > 128 })
        {
            throw new ArgumentException("The transaction reference exceeds 128 characters.", nameof(referenceId));
        }

        var next = debit ? Balance - amount : Balance + amount;
        if (next.Amount < 0m)
        {
            throw new InvalidOperationException("Insufficient wallet balance.");
        }

        // An invoice can own the input Money. Each posting needs its own EF-owned value.
        var signed = new Money(debit ? -amount.Amount : amount.Amount, Currency);
        var posting = WalletTransaction.Create(Id, TenantId, signed, kind, description, referenceId);
        _transactions.Add(posting);
        Balance = next;
        UpdatedAtUtc = DateTime.UtcNow;
        return posting;
    }
}
