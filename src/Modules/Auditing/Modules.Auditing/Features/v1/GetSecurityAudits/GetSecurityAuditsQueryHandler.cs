using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Contracts.Dtos;
using GhaylStack.Modules.Auditing.Contracts.v1.GetSecurityAudits;
using GhaylStack.Modules.Auditing.Persistence;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Auditing.Features.v1.GetSecurityAudits;

public sealed class GetSecurityAuditsQueryHandler(AuditDbContext dbContext)
    : IQueryHandler<GetSecurityAuditsQuery, IReadOnlyList<AuditSummaryDto>>
{
    public async ValueTask<IReadOnlyList<AuditSummaryDto>> Handle(
        GetSecurityAuditsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var records = dbContext.AuditRecords.AsNoTracking()
            .Where(row => row.EventType == (int)AuditEventType.Security);

        if (!string.IsNullOrWhiteSpace(query.UserId))
        {
            records = records.Where(row => row.UserId == query.UserId);
        }

        if (query.Action is { } action && action != SecurityAction.None)
        {
            // PostgreSQL renders the normalized JSONB property with a single space after the colon.
            var pattern = $"%\"action\": \"{action}\"%";
            records = records.Where(row => row.PayloadJson != null
                && EF.Functions.ILike(AuditJsonbFunctions.AsText(row.PayloadJson), pattern));
        }

        if (query.FromUtc is { } from)
        {
            records = records.Where(row => row.OccurredAtUtc >= from);
        }

        if (query.ToUtc is { } to)
        {
            records = records.Where(row => row.OccurredAtUtc <= to);
        }

        return await records
            .OrderByDescending(row => row.OccurredAtUtc)
            .Skip(query.Skip is > 0 ? query.Skip.Value : 0)
            .Take(query.Take is >= 1 and <= 200 ? query.Take.Value : 50)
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
