using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Billing.IntegrationEventHandlers;

internal static class TenantSubscriptionMaintenance
{
    public static Task ReplaceActiveSubscriptionAsync(
        BillingDbContext db, string tenantId, Guid planId, DateTime startUtc, DateTime endUtc,
        CancellationToken cancellationToken) =>
        ReplaceAsync(db, tenantId, planId, startUtc, endUtc, cancellationToken);

    internal static async Task<Guid> ReplaceAsync(
        BillingDbContext db, string tenantId, Guid planId, DateTime startUtc, DateTime? endUtc,
        CancellationToken cancellationToken)
    {
        var replacement = Subscription.Create(tenantId, planId, startUtc, endUtc);
        var previous = await FindActiveAsync(db, tenantId, cancellationToken);
        previous?.Cancel(replacement.StartUtc);
        db.Subscriptions.Add(replacement);

        // A single save retires the old term and installs its successor atomically.
        await db.SaveChangesAsync(cancellationToken);
        return replacement.Id;
    }

    public static async Task ExtendActiveSubscriptionAsync(
        BillingDbContext db, string tenantId, DateTime endUtc, CancellationToken cancellationToken)
    {
        var term = await FindActiveAsync(db, tenantId, cancellationToken);
        if (term is null)
        {
            return;
        }

        term.Extend(endUtc);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static Task<Subscription?> FindActiveAsync(
        BillingDbContext db, string tenantId, CancellationToken cancellationToken) =>
        db.Subscriptions.AsTracking().FirstOrDefaultAsync(
            term => term.TenantId == tenantId && term.Status == SubscriptionStatus.Active, cancellationToken);
}
