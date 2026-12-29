using System.Data;
using System.Data.Common;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GhaylStack.Modules.Billing.Services;

/// <summary>One attempt covers the business reads, ledger writes and any enlisted outbox write.</summary>
internal static class BillingWrite
{
    // A caller can supply a transaction with weaker isolation. Lock mutable rows before reading them.
    internal static bool NeedsRowLock(BillingDbContext db) =>
        db.Database.IsRelational() &&
        db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable;

    internal static async Task<T> RunAsync<T>(
        BillingDbContext db, Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (db.ChangeTracker.HasChanges())
        {
            throw new InvalidOperationException("Billing requires a context without pending writes.");
        }

        var ownsTransaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null &&
            System.Transactions.Transaction.Current is null;
        if (!ownsTransaction)
        {
            return await AttemptAsync(db, operation, false, cancellationToken).ConfigureAwait(false);
        }

        var strategy = db.Database.CreateExecutionStrategy();
        var attempt = 1;
        while (true)
        {
            try
            {
                return await strategy.ExecuteAsync(
                    ct => AttemptAsync(db, operation, true, ct), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (attempt < 3 && IsContention(ex))
            {
                // Re-read the winning business key, status and balance in a new transaction.
                await Task.Delay(TimeSpan.FromMilliseconds(attempt * 15), cancellationToken).ConfigureAwait(false);
                attempt++;
            }
        }
    }

    private static bool IsContention(Exception error) =>
        error is DbUpdateConcurrencyException ||
        error.GetBaseException() is DbException { SqlState: "40001" or "40P01" or "23505" };

    private static async Task<T> AttemptAsync<T>(
        BillingDbContext db, Func<CancellationToken, Task<T>> operation, bool own, CancellationToken cancellationToken)
    {
        // The usage reporter can accept newly saved snapshots before the enclosing transaction commits.
        var retainedUsage = db.ChangeTracker.Entries<UsageSnapshot>().Select(e => e.Entity).ToHashSet();
        var caller = db.Database.CurrentTransaction;
        var transaction = own
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false)
            : null;
        var checkpoint = caller?.SupportsSavepoints == true ? "billing_" + Guid.NewGuid().ToString("N") : null;
        if (checkpoint is not null)
        {
            await caller!.CreateSavepointAsync(checkpoint, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var result = await operation(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            else if (checkpoint is not null)
            {
                await caller!.ReleaseSavepointAsync(checkpoint, cancellationToken).ConfigureAwait(false);
            }

            db.ChangeTracker.AcceptAllChanges();
            return result;
        }
        catch
        {
            // SaveChanges(false) keeps failed writes identifiable even if the outbox failed after SQL succeeded.
            foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged ||
                (e.Entity is UsageSnapshot usage && !retainedUsage.Contains(usage))).ToArray())
            {
                entry.State = EntityState.Detached;
            }

            if (checkpoint is not null)
            {
                await caller!.RollbackToSavepointAsync(checkpoint, CancellationToken.None).ConfigureAwait(false);
            }
            else if (transaction?.GetDbTransaction().Connection is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
