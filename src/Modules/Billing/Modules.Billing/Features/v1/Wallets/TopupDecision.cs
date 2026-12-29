using System.Transactions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using GhaylStack.Modules.Billing.Localization;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Billing.Features.v1.Wallets;

internal static class TopupDecision
{
    public static Task<Guid> ApplyAsync(
        BillingDbContext db, Guid id, Func<TopupRequest, CancellationToken, Task<Guid>> decide,
        CancellationToken cancellationToken)
    {
        string? owner = null;
        Guid? invoice = null;
        DateTime? rejectedAt = null;
        var interruptedWrite = false;

        async Task<Guid> Apply(CancellationToken token)
        {
            // Do not replay a partially staged invoice or outbox operation in a dirty scope.
            if (interruptedWrite && db.ChangeTracker.HasChanges())
            {
                throw new DbUpdateConcurrencyException();
            }

            if (db.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
            {
                await LockRequestAsync(db, id, token);
            }

            // The identity map may predate the lock, including after a transient commit failure.
            var tracked = db.TopupRequests.Local.FindEntry(id);
            if (tracked is not null)
            {
                await tracked.ReloadAsync(token);
            }

            var request = await db.TopupRequests.AsTracking().FirstOrDefaultAsync(row => row.Id == id, token)
                ?? throw new NotFoundException($"Top-up request {id} not found.")
                    .Localized<BillingResources>("Billing.TopupRequestNotFound", id);

            owner = request.TenantId;
            interruptedWrite = true;
            var result = await decide(request, token);
            interruptedWrite = false;
            rejectedAt = request.Status == Contracts.TopupRequestStatus.Rejected ? request.DecidedAtUtc : null;
            invoice = rejectedAt is null ? result : null;
            return result;
        }

        // If the commit acknowledgement is lost, check the exact persisted outcome before retrying.
        Task<bool> WasCommitted(CancellationToken token)
        {
            var row = db.TopupRequests.AsNoTracking().Where(r => r.Id == id && r.TenantId == owner);
            return invoice is { } invoiceId
                ? row.AnyAsync(r => r.InvoiceId == invoiceId, token)
                : row.AnyAsync(r => r.Status == Contracts.TopupRequestStatus.Rejected && r.DecidedAtUtc == rejectedAt, token);
        }

        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is not null || Transaction.Current is not null)
        {
            return Apply(cancellationToken);
        }

        return db.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(Apply, WasCommitted, cancellationToken);
    }

    private static Task LockRequestAsync(BillingDbContext db, Guid id, CancellationToken cancellationToken)
    {
        // The PostgreSQL migration fixes this schema, table and primary key. The ID is a parameter.
        return db.Database.ExecuteSqlAsync(
            $"""SELECT 1 FROM billing."TopupRequests" WHERE "Id" = {id} FOR UPDATE""", cancellationToken);
    }
}
