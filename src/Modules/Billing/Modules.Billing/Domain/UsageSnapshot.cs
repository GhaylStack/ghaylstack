#nullable enable

using System;
using System.Runtime.CompilerServices;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Shared.Quota;

namespace GhaylStack.Modules.Billing.Domain;

public sealed class UsageSnapshot : BaseEntity<Guid>
{
    private UsageSnapshot() { }

    private UsageSnapshot(SnapshotKey key, Counters counters)
    {
        Id = Guid.CreateVersion7();
        (TenantId, PeriodYear, PeriodMonth, Resource) = key;
        (UsedUnits, LimitUnits) = counters;
        CapturedAtUtc = DateTime.UtcNow;
    }

    public string TenantId { get; private set; } = null!;
    public int PeriodYear { get; private set; }
    public int PeriodMonth { get; private set; }
    public QuotaResource Resource { get; private set; }
    public long UsedUnits { get; private set; }
    public long LimitUnits { get; private set; }
    public DateTime CapturedAtUtc { get; private set; }
    public long Overage => new Counters(UsedUnits, LimitUnits).Excess;

    public static UsageSnapshot Capture(
        string tenantId,
        int periodYear,
        int periodMonth,
        QuotaResource resource,
        long usedUnits,
        long limitUnits) =>
        new(Identify(tenantId, periodYear, periodMonth, resource), new Counters(usedUnits, limitUnits));

    private readonly record struct SnapshotKey(string TenantId, int Year, int Month, QuotaResource Resource);

    private static SnapshotKey Identify(string tenantId, int periodYear, int periodMonth, QuotaResource resource)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return new SnapshotKey(
            tenantId,
            InRange(periodYear, 2000, 2100),
            InRange(periodMonth, 1, 12),
            resource);
    }

    private static int InRange(
        int value,
        int minimum,
        int maximum,
        [CallerArgumentExpression(nameof(value))] string? parameter = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, minimum, parameter);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, maximum, parameter);
        return value;
    }

    private readonly record struct Counters(long Used, long Limit)
    {
        public long Excess => Used <= Limit ? 0L : checked(Used - Limit);
    }
}
