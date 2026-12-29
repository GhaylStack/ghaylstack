using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Auditing.Persistence;

public sealed class SqlAuditSink(
    IServiceScopeFactory scopeFactory,
    IAuditSerializer serializer,
    ILogger<SqlAuditSink> log) : IAuditSink
{
    public async Task WriteAsync(IReadOnlyList<AuditEnvelope> batch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Count == 0)
        {
            return;
        }

        var groups = 0;
        foreach (var partition in batch.GroupBy(entry => entry.TenantId, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await PersistAsync(partition, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException(ct);
            }
            catch (Exception)
            {
                // Delegate retries and dead-letter routing to the worker without forwarding provider data.
                throw new InvalidOperationException("Audit persistence failed for a tenant group.");
            }

            groups++;
        }

        if (log.IsEnabled(LogLevel.Debug))
        {
            log.LogDebug("Persisted an audit batch across {Count} tenant groups", groups);
        }
    }

    private async Task PersistAsync(IGrouping<string?, AuditEnvelope> partition, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var store = services.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
        var id = partition.Key ?? MultitenancyConstants.Root.Id;
        var tenant = await store.GetAsync(id);
        ct.ThrowIfCancellationRequested();
        if (tenant is null || !string.Equals(tenant.Id, id, StringComparison.Ordinal))
        {
            log.LogWarning("Could not resolve the tenant for {Count} audit events", partition.Count());
            throw new InvalidOperationException("Unresolved audit tenant.");
        }

        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        var previous = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>().MultiTenantContext;
        setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
        try
        {
            var db = services.GetRequiredService<AuditDbContext>();
            if (!string.Equals(db.TenantInfo?.Id, id, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Audit context tenant mismatch.");
            }

            var rows = new Dictionary<Guid, AuditRecord>();
            foreach (var item in partition)
            {
                ct.ThrowIfCancellationRequested();
                var row = CreateRecord(item);
                if (!rows.TryAdd(row.Id, row))
                {
                    RequireSameEvent(rows[row.Id], row);
                }
            }

            // A previous group may have committed before a later group failed. A matching
            // event is a replay. A conflicting event with the same ID must never be acknowledged.
            var ids = rows.Keys.ToArray();
            var existing = await db.AuditRecords.AsNoTracking()
                .Where(row => ids.Contains(row.Id))
                .ToListAsync(ct);
            foreach (var saved in existing)
            {
                RequireSameEvent(saved, rows[saved.Id]);
                rows.Remove(saved.Id);
            }

            if (rows.Count > 0)
            {
                db.AuditRecords.AddRange(rows.Values);
                await db.SaveChangesAsync(ct);
            }
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }

    private AuditRecord CreateRecord(AuditEnvelope entry) => new()
    {
        Id = entry.Id,
        OccurredAtUtc = entry.OccurredAtUtc,
        ReceivedAtUtc = entry.ReceivedAtUtc,
        EventType = (int)entry.EventType,
        Severity = (byte)entry.Severity,
        TenantId = entry.TenantId,
        UserId = entry.UserId,
        UserName = entry.UserName,
        TraceId = entry.TraceId,
        SpanId = entry.SpanId,
        CorrelationId = entry.CorrelationId,
        RequestId = entry.RequestId,
        Source = entry.Source,
        Tags = (long)entry.Tags,
        PayloadJson = AuditPayloadMask.Serialize(serializer, entry)
    };

    private static void RequireSameEvent(AuditRecord saved, AuditRecord incoming)
    {
        // PostgreSQL timestamps have microsecond precision and JSONB normalizes property order.
        if (saved.OccurredAtUtc.Ticks / TimeSpan.TicksPerMicrosecond != incoming.OccurredAtUtc.Ticks / TimeSpan.TicksPerMicrosecond
            || saved.ReceivedAtUtc.Ticks / TimeSpan.TicksPerMicrosecond != incoming.ReceivedAtUtc.Ticks / TimeSpan.TicksPerMicrosecond
            || saved.EventType != incoming.EventType
            || saved.Severity != incoming.Severity
            || (saved.TenantId ?? MultitenancyConstants.Root.Id) != (incoming.TenantId ?? MultitenancyConstants.Root.Id)
            || saved.UserId != incoming.UserId || saved.UserName != incoming.UserName
            || saved.TraceId != incoming.TraceId || saved.SpanId != incoming.SpanId
            || saved.CorrelationId != incoming.CorrelationId || saved.RequestId != incoming.RequestId
            || saved.Source != incoming.Source || saved.Tags != incoming.Tags
            || !JsonElement.DeepEquals(JsonElement.Parse(saved.PayloadJson), JsonElement.Parse(incoming.PayloadJson)))
        {
            throw new InvalidOperationException("Conflicting audit event identifier.");
        }
    }
}
