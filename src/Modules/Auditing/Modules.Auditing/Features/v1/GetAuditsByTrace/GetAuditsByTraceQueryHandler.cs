using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Modules.Auditing.Contracts.Dtos;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAuditsByTrace;
using GhaylStack.Modules.Auditing.Persistence;
using Mediator;

namespace GhaylStack.Modules.Auditing.Features.v1.GetAuditsByTrace;

public sealed class GetAuditsByTraceQueryHandler(AuditDbContext dbContext)
    : IQueryHandler<GetAuditsByTraceQuery, IReadOnlyList<AuditSummaryDto>>
{
    public async ValueTask<IReadOnlyList<AuditSummaryDto>> Handle(
        GetAuditsByTraceQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        return await AuditHistory.ByKeyAsync(
            dbContext, query.FromUtc, query.ToUtc,
            entry => entry.TraceId == query.TraceId,
            cancellationToken).ConfigureAwait(false);
    }
}
