using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Contracts.v1.Usage;
using GhaylStack.Modules.Billing.Features.v1.Usage.GetUsageSnapshots;
using GhaylStack.Modules.Billing.Services;
using Mediator;

namespace GhaylStack.Modules.Billing.Features.v1.Usage.CaptureUsageSnapshots;

public sealed class CaptureUsageSnapshotsCommandHandler(
    IUsageReporter reporter,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    : ICommandHandler<CaptureUsageSnapshotsCommand, IReadOnlyList<UsageSnapshotDto>>
{
    public async ValueTask<IReadOnlyList<UsageSnapshotDto>> Handle(
        CaptureUsageSnapshotsCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = new BillingReadScope(tenantAccessor).Target(command.TenantId);
        var rows = await reporter.CaptureForPeriodAsync(
            tenant, command.PeriodYear, command.PeriodMonth, cancellationToken);
        return rows.Select(row => row.ToDto()).ToList();
    }
}
