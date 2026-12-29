using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.Persistence;
using GhaylStack.Framework.Eventing.Telemetry;
using GhaylStack.Framework.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Eventing.Outbox;

public sealed partial class EfCoreOutboxStore(
    EventingDbContext dbContext,
    IEventSerializer serializer,
    ILogger<EfCoreOutboxStore> logger,
    TimeProvider timeProvider,
    IOptions<EventingOptions> options,
    AmbientDbTransactionRegistry ambientTransactions) : IOutboxStore
{
    private readonly EventingOptions _settings = options?.Value ?? throw new ArgumentNullException(nameof(options));

    public async Task AddAsync(IIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        ct.ThrowIfCancellationRequested();
        var row = new OutboxMessage
        {
            Id = @event.Id,
            CreatedOnUtc = @event.OccurredOnUtc,
            Type = @event.GetType().AssemblyQualifiedName!,
            Payload = serializer.Serialize(@event),
            TenantId = @event.TenantId,
            CorrelationId = @event.CorrelationId
        };

        // A wrapper returned by UseTransactionAsync borrows the owner's transaction.
        // Dispose the wrapper at the end of this write, even if the caller's scope lives on.
        var enlistment = await BorrowTransactionAsync(ct).ConfigureAwait(false);
        try
        {
            dbContext.OutboxMessages.Add(row);
            await SaveAndDetachAsync([row], ct).ConfigureAwait(false);
        }
        finally
        {
            if (enlistment is not null)
            {
                await enlistment.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task<IDbContextTransaction?> BorrowTransactionAsync(CancellationToken ct)
    {
        var database = dbContext.Database;
        if (!database.IsRelational())
        {
            return null;
        }

        var connection = database.GetDbConnection();
        var transaction = ambientTransactions.Find(connection);
        if (transaction is null || ReferenceEquals(database.CurrentTransaction?.GetDbTransaction(), transaction))
        {
            return null;
        }

        if (!ReferenceEquals(transaction.Connection, connection) || database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("The event store could not join the active database transaction.");
        }

        return await database.UseTransactionAsync(transaction, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OutboxMessage>> ClaimBatchAsync(
        int batchSize, string claimedBy, TimeSpan lease, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(claimedBy);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(claimedBy.Length, 128);
        ct.ThrowIfCancellationRequested();
        int size = batchSize > 0 ? batchSize : _settings.Batch;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var until = now.Add(lease > TimeSpan.Zero ? lease : _settings.ClaimDuration);
        if (dbContext.Database.IsNpgsql())
        {
            // Fetch the actual timestamps stored by PostgreSQL. The server's precision
            // differs from DateTime ticks and the deadline is also a concurrency token.
            return await dbContext.OutboxMessages.FromSql($"""
                WITH ready AS (
                    SELECT "Id" FROM framework."OutboxMessages"
                    WHERE NOT "IsDead" AND "ProcessedOnUtc" IS NULL
                      AND ("NextRetryAt" IS NULL OR "NextRetryAt" <= {now})
                      AND ("ClaimedUntilUtc" IS NULL OR "ClaimedUntilUtc" < {now})
                    ORDER BY "CreatedOnUtc", "Id"
                    LIMIT {size} FOR UPDATE SKIP LOCKED
                ), leased AS (
                    UPDATE framework."OutboxMessages" AS msg
                       SET "ClaimedUntilUtc" = {until}, "ClaimedBy" = {claimedBy}
                      FROM ready WHERE msg."Id" = ready."Id"
                    RETURNING msg.*
                )
                SELECT * FROM leased ORDER BY "CreatedOnUtc", "Id"
                """).AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        }

        SingleDispatcherOnly(logger);
        var rows = await dbContext.OutboxMessages
            .Where(row => !row.IsDead && row.ProcessedOnUtc == null
                && (row.NextRetryAt == null || row.NextRetryAt <= now)
                && (row.ClaimedUntilUtc == null || row.ClaimedUntilUtc < now))
            .OrderBy(row => row.CreatedOnUtc).ThenBy(row => row.Id)
            .Take(size).AsTracking().ToListAsync(ct).ConfigureAwait(false);
        foreach (var row in rows)
        {
            row.ClaimedBy = claimedBy;
            row.ClaimedUntilUtc = until;
        }

        if (rows.Count != 0)
        {
            await SaveAndDetachAsync(rows, ct).ConfigureAwait(false);
        }

        return rows;
    }

    public Task MarkAsProcessedAsync(OutboxMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        return CompleteAsync(message, null, false, ct);
    }

    public Task MarkAsFailedAsync(OutboxMessage message, string error, bool isDead, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(error);
        return CompleteAsync(message, DeliveryFailure.SafeReason(error), isDead, ct);
    }

    private async Task CompleteAsync(OutboxMessage message, string? failure, bool dead, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        DateTime? processed = failure is null ? now : null;
        DateTime? retryAt = failure is null || dead ? null : now.Add(_settings.RetryDelay(message.RetryCount));
        int attempts = failure is null || message.RetryCount == int.MaxValue ? message.RetryCount : message.RetryCount + 1;
        var owned = dbContext.OutboxMessages.Where(row => row.Id == message.Id
            && !row.IsDead && row.ProcessedOnUtc == null && row.RetryCount == message.RetryCount
            && row.ClaimedBy == message.ClaimedBy && row.ClaimedUntilUtc == message.ClaimedUntilUtc);

        if (dbContext.Database.IsRelational())
        {
            int affected = await owned.ExecuteUpdateAsync(update => update
                .SetProperty(row => row.ClaimedBy, (string?)null)
                .SetProperty(row => row.ClaimedUntilUtc, (DateTime?)null)
                .SetProperty(row => row.ProcessedOnUtc, processed)
                .SetProperty(row => row.RetryCount, attempts)
                .SetProperty(row => row.IsDead, dead)
                .SetProperty(row => row.NextRetryAt, retryAt)
                .SetProperty(row => row.LastError, failure), ct).ConfigureAwait(false);
            if (affected == 0)
            {
                throw LostClaim();
            }
        }
        else
        {
            var current = await owned.AsTracking().SingleOrDefaultAsync(ct).ConfigureAwait(false) ?? throw LostClaim();
            ApplyOutcome(current);
            await SaveAndDetachAsync([current], ct).ConfigureAwait(false);
        }

        ApplyOutcome(message);
        if (dead)
        {
            EventingTelemetry.OutboxDeadLettered.Add(1);
        }

        void ApplyOutcome(OutboxMessage row)
        {
            row.ClaimedBy = null;
            row.ClaimedUntilUtc = null;
            row.ProcessedOnUtc = processed;
            row.RetryCount = attempts;
            row.IsDead = dead;
            row.NextRetryAt = retryAt;
            row.LastError = failure;
        }
    }

    private static DbUpdateConcurrencyException LostClaim() =>
        new("The outbox message has changed since it was claimed.");

    public async Task<IReadOnlyList<OutboxMessage>> GetDeadLetteredAsync(int max, CancellationToken ct = default) =>
        await dbContext.OutboxMessages.AsNoTracking().Where(row => row.IsDead)
            .OrderBy(row => row.CreatedOnUtc).ThenBy(row => row.Id)
            .Take(max > 0 ? max : 100).ToListAsync(ct).ConfigureAwait(false);

    public async Task<int> RedriveDeadLettersAsync(IReadOnlyCollection<Guid>? ids, CancellationToken ct = default)
    {
        var dead = dbContext.OutboxMessages.Where(row => row.IsDead);
        if (ids is { Count: > 0 })
        {
            var keys = ids.ToArray();
            dead = dead.Where(row => keys.Contains(row.Id));
        }

        int count;
        if (dbContext.Database.IsRelational())
        {
            count = await dead.ExecuteUpdateAsync(update => update
                .SetProperty(row => row.IsDead, false)
                .SetProperty(row => row.ProcessedOnUtc, (DateTime?)null)
                .SetProperty(row => row.RetryCount, 0)
                .SetProperty(row => row.NextRetryAt, (DateTime?)null)
                .SetProperty(row => row.LastError, (string?)null)
                .SetProperty(row => row.ClaimedBy, (string?)null)
                .SetProperty(row => row.ClaimedUntilUtc, (DateTime?)null), ct).ConfigureAwait(false);
        }
        else
        {
            var rows = await dead.AsTracking().ToListAsync(ct).ConfigureAwait(false);
            foreach (var row in rows)
            {
                row.IsDead = false;
                row.ProcessedOnUtc = null;
                row.RetryCount = 0;
                row.NextRetryAt = null;
                row.LastError = null;
                row.ClaimedBy = null;
                row.ClaimedUntilUtc = null;
            }

            count = rows.Count;
            if (count > 0)
            {
                await SaveAndDetachAsync(rows, ct).ConfigureAwait(false);
            }
        }

        if (count > 0)
        {
            EventingTelemetry.OutboxRedriven.Add(count);
        }

        return count;
    }

    private async Task SaveAndDetachAsync(List<OutboxMessage> rows, CancellationToken ct)
    {
        try
        {
            await dbContext.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            foreach (var row in rows)
            {
                dbContext.Entry(row).State = EntityState.Detached;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Event store requires a single dispatcher on this database provider.")]
    private static partial void SingleDispatcherOnly(ILogger logger);
}
