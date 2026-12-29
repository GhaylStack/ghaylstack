using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Domain;

namespace GhaylStack.Modules.Billing.Mappings;

internal static class WalletMappings
{
    public static WalletTransactionDto ToDto(this WalletTransaction t) =>
        new(t.Id, t.Amount.Amount, t.Kind.ToString(), t.Description, t.ReferenceId, t.CreatedAtUtc);

    public static WalletDto ToDto(this Wallet w, int recentCount = 10)
    {
        var history = w.Transactions
            .Where(t => t.WalletId == w.Id && string.Equals(t.TenantId, w.TenantId, StringComparison.Ordinal))
            .OrderByDescending(t => t.CreatedAtUtc)
            .ThenByDescending(t => t.Id)
            .Take(recentCount)
            .Select(t => t.ToDto())
            .ToArray();

        return new WalletDto(
            w.Id, w.TenantId, w.Currency, w.Balance.Amount, w.Status.ToString(), w.CreatedAtUtc,
            history, SupportsCurrencyAwareTopups: true);
    }

    public static TopupRequestDto ToDto(this TopupRequest r) =>
        new(r.Id, r.TenantId, r.Amount.Amount, r.Amount.Currency, r.Note, r.Status.ToString(),
            r.InvoiceId, r.RequestedBy, r.DecisionNote, r.CreatedAtUtc, r.DecidedAtUtc, r.CompletedAtUtc);
}
