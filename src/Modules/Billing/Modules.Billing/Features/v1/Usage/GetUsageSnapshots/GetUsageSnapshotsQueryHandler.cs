using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Contracts.v1.Usage;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Billing.Features.v1.Usage.GetUsageSnapshots;

public sealed class GetUsageSnapshotsQueryHandler(
    BillingDbContext dbContext,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    : IQueryHandler<GetUsageSnapshotsQuery, IReadOnlyList<UsageSnapshotDto>>
{
    public async ValueTask<IReadOnlyList<UsageSnapshotDto>> Handle(
        GetUsageSnapshotsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var tenant = new BillingReadScope(tenantAccessor).ListFilter(query.TenantId);
        var snapshots = dbContext.UsageSnapshots.AsNoTracking();
        if (tenant is not null)
        {
            snapshots = snapshots.Where(row => row.TenantId == tenant);
        }

        if (query.PeriodYear is { } year)
        {
            snapshots = snapshots.Where(row => row.PeriodYear == year);
        }

        if (query.PeriodMonth is { } month)
        {
            snapshots = snapshots.Where(row => row.PeriodMonth == month);
        }

        return await snapshots.OrderByDescending(row => row.PeriodYear)
            .ThenByDescending(row => row.PeriodMonth)
            .ThenBy(row => row.TenantId)
            .ThenBy(row => row.Resource)
            .Select(row => row.ToDto())
            .ToListAsync(cancellationToken);
    }
}

internal static class UsageSnapshotMappings
{
    internal static UsageSnapshotDto ToDto(this UsageSnapshot row) =>
        new(row.Id, row.TenantId, row.PeriodYear, row.PeriodMonth, row.Resource,
            row.UsedUnits, row.LimitUnits, row.Overage, row.CapturedAtUtc);
}
