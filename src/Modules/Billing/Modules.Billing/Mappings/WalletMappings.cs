using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Domain;

namespace GhaylStack.Modules.Billing.Mappings;

internal static class WalletMappings
{
    public static WalletTransactionDto ToDto(this WalletTransaction t) =>
        new(
            Id: t.Id,
            Amount: t.Amount.Amount,
            Kind: t.Kind.ToString(),
            Description: t.Description,
            ReferenceId: t.ReferenceId,
            CreatedAtUtc: t.CreatedAtUtc);

    public static WalletDto ToDto(this Wallet w, int recentCount = 10) =>
        new(
            Id: w.Id,
            TenantId: w.TenantId,
            Currency: w.Currency,
            Balance: w.Balance.Amount,
            Status: w.Status.ToString(),
            CreatedAtUtc: w.CreatedAtUtc,
            RecentTransactions: RecentTransactions(w, recentCount),
            SupportsCurrencyAwareTopups: true);

    public static TopupRequestDto ToDto(this TopupRequest r)
    {
        var requested = r.Amount;
        return new TopupRequestDto(
            Id: r.Id,
            TenantId: r.TenantId,
            Amount: requested.Amount,
            Currency: requested.Currency,
            Note: r.Note,
            Status: r.Status.ToString(),
            InvoiceId: r.InvoiceId,
            RequestedBy: r.RequestedBy,
            DecisionNote: r.DecisionNote,
            CreatedAtUtc: r.CreatedAtUtc,
            DecidedAtUtc: r.DecidedAtUtc,
            CompletedAtUtc: r.CompletedAtUtc);
    }

    private static WalletTransactionDto[] RecentTransactions(Wallet owner, int count)
    {
        if (count <= 0)
        {
            return [];
        }

        var history =
            from entry in owner.Transactions
            where entry.WalletId == owner.Id
                && string.Equals(entry.TenantId, owner.TenantId, StringComparison.Ordinal)
            orderby entry.CreatedAtUtc descending, entry.Id descending
            select entry;

        return history.Take(count).Select(static entry => entry.ToDto()).ToArray();
    }
}
