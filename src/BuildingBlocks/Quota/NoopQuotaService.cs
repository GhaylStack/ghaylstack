using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Shared.Quota;

namespace GhaylStack.Framework.Quota;

/// <summary>Reports unlimited capacity and zero usage while quotas are disabled.</summary>
public sealed class NoopQuotaService : IQuotaService
{
    private const long UntrackedUsage = 0L;

    public ValueTask<QuotaCheckResult> CheckAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default) =>
        AllowUntracked(resource);

    public ValueTask<QuotaCheckResult> CheckAndRecordAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default) =>
        AllowUntracked(resource);

    public ValueTask<long> RecordAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default) =>
        ValueTask.FromResult(UntrackedUsage);

    public ValueTask<long> GetCurrentAsync(
        string tenantId, QuotaResource resource, CancellationToken ct = default) =>
        ValueTask.FromResult(UntrackedUsage);

    public ValueTask<long> GetForPeriodAsync(
        string tenantId, QuotaResource resource, int year, int month, CancellationToken ct = default)
    {
        QuotaPeriodValidator.Validate(year, month);
        return ValueTask.FromResult(UntrackedUsage);
    }

    private static ValueTask<QuotaCheckResult> AllowUntracked(QuotaResource resource) =>
        ValueTask.FromResult(QuotaCheckResult.Unlimited(resource, UntrackedUsage));
}
