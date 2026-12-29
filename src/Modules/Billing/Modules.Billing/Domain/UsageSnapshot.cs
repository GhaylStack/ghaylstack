using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Shared.Quota;

namespace GhaylStack.Modules.Billing.Domain;

public sealed class UsageSnapshot : BaseEntity<Guid>
{
    private UsageSnapshot() { }

    public string TenantId { get; private set; } = null!;
    public int PeriodYear { get; private set; }
    public int PeriodMonth { get; private set; }
    public QuotaResource Resource { get; private set; }
    public long UsedUnits { get; private set; }
    public long LimitUnits { get; private set; }
    public DateTime CapturedAtUtc { get; private set; }
    public long Overage => UsedUnits <= LimitUnits ? 0 : checked(UsedUnits - LimitUnits);

    public static UsageSnapshot Capture(
        string tenantId, int periodYear, int periodMonth, QuotaResource resource, long usedUnits, long limitUnits)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentOutOfRangeException.ThrowIfLessThan(periodYear, 2000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(periodYear, 2100);
        ArgumentOutOfRangeException.ThrowIfLessThan(periodMonth, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(periodMonth, 12);

        return new UsageSnapshot
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            PeriodYear = periodYear,
            PeriodMonth = periodMonth,
            Resource = resource,
            UsedUnits = usedUnits,
            LimitUnits = limitUnits,
            CapturedAtUtc = DateTime.UtcNow
        };
    }
}
