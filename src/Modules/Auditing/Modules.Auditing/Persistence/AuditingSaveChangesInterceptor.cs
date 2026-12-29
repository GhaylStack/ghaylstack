using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GhaylStack.Modules.Auditing.Persistence;

public sealed class AuditingSaveChangesInterceptor(
    IAuditPublisher publisher,
    TimeProvider timeProvider) : SaveChangesInterceptor
{
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        var context = eventData.Context;
        if (context is null or AuditDbContext)
        {
            return result;
        }

        var candidates = context.ChangeTracker.Entries().Where(entry =>
            entry.Entity is not IAuditExempt &&
            entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
        var changes = EntityDiffBuilder.Build(candidates);
        if (changes.Count == 0)
        {
            return result;
        }

        // These events describe the pending unit of work. A transaction can still roll back.
        var transaction = context.Database.CurrentTransaction?.TransactionId.ToString();
        var groups = changes.Where(change => change.Changes.Count > 0)
            .GroupBy(change => new
            {
                change.DbContext, change.Schema, change.Table, change.EntityName, change.Key, change.Operation
            });

        foreach (var group in groups)
        {
            var key = group.Key;
            var payload = new EntityChangeEventPayload(
                key.DbContext, key.Schema, key.Table, key.EntityName, key.Key, key.Operation,
                group.SelectMany(change => change.Changes).ToArray(), transaction);
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var envelope = new AuditEnvelope(
                Guid.CreateVersion7(), now, now, AuditEventType.EntityChange, AuditSeverity.Information,
                tenantId: null, userId: null, userName: null, traceId: null, spanId: null,
                correlationId: null, requestId: null, source: context.GetType().Name, tags: AuditTag.None,
                payload: payload);
            await publisher.PublishAsync(envelope, cancellationToken);
        }

        return result;
    }
}
