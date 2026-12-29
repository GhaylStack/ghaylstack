using GhaylStack.Framework.Core.Context;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Contracts.Dtos;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAuditSummary;
using GhaylStack.Modules.Auditing.Features.v1.GetAudits;
using GhaylStack.Modules.Auditing.Persistence;
using GhaylStack.Modules.Identity.Contracts.Services;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Auditing.Features.v1.GetAuditSummary;

public sealed class GetAuditSummaryQueryHandler(
    AuditDbContext dbContext,
    ICurrentUser currentUser,
    IUserPermissionService permissions,
    TimeProvider timeProvider) : IQueryHandler<GetAuditSummaryQuery, AuditSummaryAggregateDto>
{
    public const int MaxWindowDays = GetAuditsQueryHandler.MaxWindowDays;
    public static readonly TimeSpan MaxWindow = GetAuditsQueryHandler.MaxWindow;
    public static readonly TimeSpan DefaultWindow = GetAuditsQueryHandler.DefaultWindow;

    public async ValueTask<AuditSummaryAggregateDto> Handle(GetAuditSummaryQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var read = new AuditRead(dbContext, currentUser, permissions, timeProvider);
        var visible = await read.WindowAsync(query.TenantId, query.FromUtc, query.ToUtc,
            "Error.Auditing.CrossTenantSummaryForbidden", cancellationToken).ConfigureAwait(false);

        // A single grouped statement gives all four distributions the same database snapshot.
        var counts = visible.GroupBy(row => new { row.EventType, row.Severity, row.Source, row.TenantId })
            .Select(group => new { group.Key, Total = group.LongCount() });
        var types = new Dictionary<AuditEventType, long>();
        var severities = new Dictionary<AuditSeverity, long>();
        var sources = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var tenants = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        await foreach (var entry in counts.AsAsyncEnumerable().WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            var eventType = (AuditEventType)entry.Key.EventType;
            var severity = (AuditSeverity)entry.Key.Severity;
            types[eventType] = types.GetValueOrDefault(eventType) + entry.Total;
            severities[severity] = severities.GetValueOrDefault(severity) + entry.Total;
            if (entry.Key.Source is { } source)
            {
                sources[source] = sources.GetValueOrDefault(source) + entry.Total;
            }

            if (entry.Key.TenantId is { } tenant)
            {
                tenants[tenant] = tenants.GetValueOrDefault(tenant) + entry.Total;
            }
        }

        return new AuditSummaryAggregateDto
        {
            EventsByType = types,
            EventsBySeverity = severities,
            EventsBySource = sources,
            EventsByTenant = tenants
        };
    }
}
