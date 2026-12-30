using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Modules.Auditing.Contracts.Dtos;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAuditsByCorrelation;
using GhaylStack.Modules.Auditing.Features.v1.GetAudits;
using GhaylStack.Modules.Auditing.Persistence;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Auditing.Features.v1.GetAuditsByCorrelation
{
    public sealed class GetAuditsByCorrelationQueryHandler(AuditDbContext dbContext)
        : IQueryHandler<GetAuditsByCorrelationQuery, IReadOnlyList<AuditSummaryDto>>
    {
        public async ValueTask<IReadOnlyList<AuditSummaryDto>> Handle(
            GetAuditsByCorrelationQuery query, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(query);
            cancellationToken.ThrowIfCancellationRequested();

            return await AuditHistory.ByKeyAsync(
                dbContext, query.FromUtc, query.ToUtc,
                entry => entry.CorrelationId == query.CorrelationId,
                cancellationToken).ConfigureAwait(false);
        }
    }
}

namespace GhaylStack.Modules.Auditing.Features.v1
{
    // Key and security lookups retain the context tenant and have no implicit time window.
    internal static class AuditHistory
    {
        internal static IQueryable<AuditRecord> Between(
            AuditDbContext database, DateTime? fromUtc, DateTime? toUtc)
        {
            var records = database.AuditRecords.AsNoTracking();
            if (fromUtc is DateTime start)
            {
                records = records.Where(entry => entry.OccurredAtUtc >= start);
            }

            if (toUtc is DateTime end)
            {
                records = records.Where(entry => entry.OccurredAtUtc <= end);
            }

            return records;
        }

        internal static Task<List<AuditSummaryDto>> ByKeyAsync(
            AuditDbContext database, DateTime? fromUtc, DateTime? toUtc,
            Expression<Func<AuditRecord, bool>> match, CancellationToken cancellationToken) =>
            Between(database, fromUtc, toUtc)
                .Where(match)
                .OrderBy(entry => entry.OccurredAtUtc)
                .Select(AuditRead.Summary)
                .ToListAsync(cancellationToken);
    }
}
