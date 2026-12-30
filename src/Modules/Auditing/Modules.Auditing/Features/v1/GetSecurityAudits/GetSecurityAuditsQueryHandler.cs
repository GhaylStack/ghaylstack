using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Contracts.Dtos;
using GhaylStack.Modules.Auditing.Contracts.v1.GetSecurityAudits;
using GhaylStack.Modules.Auditing.Features.v1.GetAudits;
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
        cancellationToken.ThrowIfCancellationRequested();

        var records = AuditHistory.Between(dbContext, query.FromUtc, query.ToUtc)
            .Where(entry => entry.EventType == (int)AuditEventType.Security);

        if (!string.IsNullOrWhiteSpace(query.UserId))
        {
            records = records.Where(entry => entry.UserId == query.UserId);
        }

        if (query.Action is SecurityAction action && action != SecurityAction.None)
        {
            // PostgreSQL renders JSONB with a space after the colon, including in nested objects.
            var pattern = $"%\"action\": \"{action}\"%";
            records = records.Where(entry => entry.PayloadJson != null &&
                EF.Functions.ILike(AuditJsonbFunctions.AsText(entry.PayloadJson), pattern));
        }

        var offset = Math.Max(query.Skip.GetValueOrDefault(), 0);
        var size = query.Take is int count and >= 1 and <= 200 ? count : 50;
        return await records
            .OrderByDescending(entry => entry.OccurredAtUtc)
            .Skip(offset)
            .Take(size)
            .Select(AuditRead.Summary)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
