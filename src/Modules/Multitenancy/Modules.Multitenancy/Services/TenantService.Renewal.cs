using System.Diagnostics.CodeAnalysis;
using Finbuckle.MultiTenant.Stores;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.v1.Plans;
using GhaylStack.Modules.Multitenancy.Contracts.Events;
using GhaylStack.Modules.Multitenancy.Contracts.v1.RenewTenant;
using GhaylStack.Modules.Multitenancy.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Multitenancy.Services;

public sealed partial class TenantService
{
    internal async Task<RenewTenantCommandResponse> RenewSubscriptionAsync(
        RenewTenantCommand command, IMediator mediator, ITransactionalOutboxWriter writer,
        string defaultPlanKey, TimeProvider eventClock, CancellationToken ct)
    {
        if (_db is null || !_db.Database.IsRelational() || _db.Database.CurrentTransaction is not null
            || System.Transactions.Transaction.Current is not null || ExecutionStrategy.Current is not null)
        {
            throw new InvalidOperationException("Multitenancy.TransactionalRenewalRequired");
        }

        var cache = TenantCache.Find(_services);
        var operation = new Renewal(command, defaultPlanKey, writer, eventClock, cache);

        // Billing may use a second context on the same physical connection.
        // Resolve the candidate before acquiring a transaction, then check its
        // selection against the locked row. Only a no-write conflict can loop.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var observed = await _db.Set<AppTenantInfo>().AsNoTracking()
                .Where(t => t.Id == command.TenantId).Select(t => new { t.Id, t.Plan })
                .SingleOrDefaultAsync(ct).ConfigureAwait(false);
            RequireIdentity(command.TenantId, observed?.Id);

            var key = operation.SelectKey(observed!.Plan);
            var term = await mediator.Send(new GetPlanTermQuery(key), ct).ConfigureAwait(false);
            if (term is null || term.PlanId == Guid.Empty || string.IsNullOrWhiteSpace(term.Key) || term.TermMonths <= 0)
            {
                throw new InvalidOperationException("Multitenancy.InvalidBillingTerm");
            }

            var result = await new SingleAttempt(_db).ExecuteAsync(
                token => TryRenewAsync(operation, key, term, token), ct).ConfigureAwait(false);
            if (result is not null)
            {
                await EvictAfterCommitAsync(cache, result.TenantId).ConfigureAwait(false);
                return result;
            }
        }

        throw new InvalidOperationException("Multitenancy.SubscriptionPlanConflict");
    }

    private async Task<RenewTenantCommandResponse?> TryRenewAsync(
        Renewal operation, string key, PlanTermResponse term, CancellationToken ct)
    {
        var id = operation.Command.TenantId;
        var transaction = await _db.Database.BeginTransactionAsync(TenantRenewalLock.Isolation(_db), ct)
            .ConfigureAwait(false);
        await using var lifetime = transaction.ConfigureAwait(false);
        var committing = false;
        try
        {
            var tenant = await TenantRenewalLock.SelectForUpdate(_db, id).SingleOrDefaultAsync(ct)
                .ConfigureAwait(false);
            RequireIdentity(id, tenant?.Id);
            if (!string.Equals(operation.SelectKey(tenant!.Plan), key, StringComparison.Ordinal))
            {
                return null;
            }

            RequireEnlistment(operation.Writer, transaction);
            DetachOldSnapshot(id);
            if (operation.Cache is not null)
            {
                await operation.Cache.RemoveAsync(id).ConfigureAwait(false);
            }

            ct.ThrowIfCancellationRequested();
            var (start, end) = Observe(tenant).Renew(term.TermMonths);
            var changed = !string.Equals(tenant.Plan, term.Key, StringComparison.OrdinalIgnoreCase);
            var plan = changed ? term.Key : tenant.Plan;
            var count = await _db.Set<AppTenantInfo>().Where(t => t.Id == id)
                .ExecuteUpdateAsync(values => values.SetProperty(t => t.ValidUpto, end)
                    .SetProperty(t => t.Plan, plan), ct).ConfigureAwait(false);
            if (count != 1)
            {
                throw new InvalidOperationException("Multitenancy.RenewalUpdateFailed");
            }

            var notification = new TenantRenewedIntegrationEvent(
                Id: Guid.NewGuid(), OccurredOnUtc: operation.Clock.GetUtcNow().UtcDateTime,
                TenantId: id, CorrelationId: Guid.NewGuid().ToString("D"), Source: "Multitenancy",
                PlanId: term.PlanId, PlanKey: term.Key, PeriodStartUtc: start, PeriodEndUtc: end,
                PlanChanged: changed);
            RequireEnlistment(operation.Writer, transaction);
            await operation.Writer.AddAsync(notification, ct).ConfigureAwait(false);

            // Past the last cancellation point the outcome depends only on
            // the database. An ambiguous commit must never be replayed.
            ct.ThrowIfCancellationRequested();
            committing = true;
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new RenewTenantCommandResponse(id, end, term.Key, changed);
        }
        finally
        {
            if (!committing)
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static void RequireIdentity(string id, string? actualId)
    {
        if (actualId is null)
        {
            throw new NotFoundException().Localized<MultitenancyResources>("Multitenancy.TenantNotFound", id);
        }

        if (!string.Equals(actualId, id, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Multitenancy.InvalidTenantStatus");
        }
    }

    private static void RequireEnlistment(ITransactionalOutboxWriter writer, IDbContextTransaction transaction)
    {
        if (!writer.IsEnlistedIn(transaction.GetDbTransaction()))
        {
            throw new InvalidOperationException("Multitenancy.TransactionalRenewalRequired");
        }
    }

    private void DetachOldSnapshot(string id)
    {
        var entry = _db.ChangeTracker.Entries<AppTenantInfo>()
            .SingleOrDefault(t => string.Equals(t.Entity.Id, id, StringComparison.Ordinal));
        if (entry is null)
        {
            return;
        }

        if (entry.State != EntityState.Unchanged)
        {
            throw new InvalidOperationException("Multitenancy.PendingTenantChanges");
        }

        entry.State = EntityState.Detached;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "Cache provider failures after commit cannot turn a durable renewal into a failed command.")]
    private async Task EvictAfterCommitAsync(DistributedCacheStore<AppTenantInfo>? cache, string id)
    {
        if (cache is null)
        {
            return;
        }

        try
        {
            // A concurrent cache fill may have read the old committed row.
            // An eviction cannot overwrite a subsequent renewal's newer grant.
            await cache.RemoveAsync(id).ConfigureAwait(false);
        }
        catch (Exception)
        {
            RenewalCacheFailure(_logger, id);
        }
    }

    [LoggerMessage(12006, LogLevel.Warning,
        "Renewal committed for tenant {TenantId}. The final catalog cache eviction failed.")]
    private static partial void RenewalCacheFailure(ILogger logger, string tenantId);

    private sealed record Renewal(RenewTenantCommand Command, string DefaultKey,
        ITransactionalOutboxWriter Writer, TimeProvider Clock, DistributedCacheStore<AppTenantInfo>? Cache)
    {
        internal string SelectKey(string? current)
        {
            if (!string.IsNullOrWhiteSpace(Command.PlanKey))
            {
                return Command.PlanKey;
            }

            return string.IsNullOrWhiteSpace(current) ? DefaultKey : current;
        }
    }

    // EF consults the active strategy for nested catalog and outbox commands.
    // This keeps application-level transactions compatible with retry-enabled
    // providers without letting a transient lost acknowledgement add a term.
    private sealed class SingleAttempt(DbContext db) : ExecutionStrategy(db, 0, TimeSpan.Zero)
    {
        protected override bool ShouldRetryOn(Exception exception) => false;
    }
}
