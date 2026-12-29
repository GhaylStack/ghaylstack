using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Contracts.Dtos;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAuditsByTrace;
using GhaylStack.Modules.Auditing.Persistence;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Auditing.Features.v1.GetAuditsByTrace;

public sealed class GetAuditsByTraceQueryHandler(AuditDbContext dbContext)
    : IQueryHandler<GetAuditsByTraceQuery, IReadOnlyList<AuditSummaryDto>>
{
    public async ValueTask<IReadOnlyList<AuditSummaryDto>> Handle(
        GetAuditsByTraceQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var records = dbContext.AuditRecords.AsNoTracking()
            .Where(row => row.TraceId == query.TraceId);

        if (query.FromUtc is { } from)
        {
            records = records.Where(row => row.OccurredAtUtc >= from);
        }

        if (query.ToUtc is { } to)
        {
            records = records.Where(row => row.OccurredAtUtc <= to);
        }

        return await records
            .OrderBy(row => row.OccurredAtUtc)
            .Select(row => new AuditSummaryDto
            {
                Id = row.Id,
                OccurredAtUtc = row.OccurredAtUtc,
                EventType = (AuditEventType)row.EventType,
                Severity = (AuditSeverity)row.Severity,
                TenantId = row.TenantId,
                UserId = row.UserId,
                UserName = row.UserName,
                TraceId = row.TraceId,
                CorrelationId = row.CorrelationId,
                RequestId = row.RequestId,
                Source = row.Source,
                Tags = (AuditTag)row.Tags
            })
            .ToListAsync(cancellationToken);
    }
}
