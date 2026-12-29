using GhaylStack.Framework.Eventing.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Framework.Eventing.Inbox;

public sealed class EfCoreInboxStore(EventingDbContext dbContext, TimeProvider timeProvider) : IInboxStore
{
    public Task<bool> HasProcessedAsync(Guid eventId, string handlerName, CancellationToken ct = default) =>
        dbContext.InboxMessages.AnyAsync(row => row.Id == eventId && row.HandlerName == handlerName, ct);

    public async Task MarkProcessedAsync(
        Guid eventId, string handlerName, string? tenantId, string eventType, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(handlerName);
        ArgumentNullException.ThrowIfNull(eventType);
        ct.ThrowIfCancellationRequested();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        // Only the event/handler key is idempotent. A different constraint violation must escape.
        if (dbContext.Database.IsNpgsql())
        {
            await dbContext.Database.ExecuteSqlAsync($"""
                INSERT INTO framework."InboxMessages" ("Id", "HandlerName", "TenantId", "EventType", "ProcessedOnUtc")
                VALUES ({eventId}, {handlerName}, {tenantId}, {eventType}, {now})
                ON CONFLICT ("Id", "HandlerName") DO NOTHING
                """, ct).ConfigureAwait(false);
            return;
        }

        if (dbContext.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            await dbContext.Database.ExecuteSqlAsync($"""
                INSERT INTO "InboxMessages" ("Id", "HandlerName", "TenantId", "EventType", "ProcessedOnUtc")
                VALUES ({eventId}, {handlerName}, {tenantId}, {eventType}, {now})
                ON CONFLICT ("Id", "HandlerName") DO NOTHING
                """, ct).ConfigureAwait(false);
            return;
        }

        if (await HasProcessedAsync(eventId, handlerName, ct).ConfigureAwait(false))
        {
            return;
        }

        var added = dbContext.InboxMessages.Add(new InboxMessage
        {
            Id = eventId,
            HandlerName = handlerName,
            TenantId = tenantId,
            EventType = eventType,
            ProcessedOnUtc = now
        });

        try
        {
            await dbContext.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException failure) when (failure.Entries.Count == 1 && failure.Entries[0].Entity == added.Entity)
        {
            if (!await HasProcessedAsync(eventId, handlerName, ct).ConfigureAwait(false))
            {
                throw;
            }
        }
        finally
        {
            added.State = EntityState.Detached;
        }
    }
}
