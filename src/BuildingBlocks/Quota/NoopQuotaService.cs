using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Shared.Quota;

namespace GhaylStack.Framework.Quota;

/// <summary>Reports unlimited capacity and zero usage while quotas are disabled.</summary>
public sealed class NoopQuotaService : IQuotaService
{
    public ValueTask<QuotaCheckResult> CheckAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default) =>
        ValueTask.FromResult(QuotaCheckResult.Unlimited(resource, 0L));

    public ValueTask<QuotaCheckResult> CheckAndRecordAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default) =>
        CheckAsync(tenantId, resource, amount, ct);

    public ValueTask<long> RecordAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default) =>
        ValueTask.FromResult(0L);

    public ValueTask<long> GetCurrentAsync(
        string tenantId, QuotaResource resource, CancellationToken ct = default) =>
        ValueTask.FromResult(0L);

    public ValueTask<long> GetForPeriodAsync(
        string tenantId, QuotaResource resource, int year, int month, CancellationToken ct = default)
    {
        QuotaPeriodValidator.Validate(year, month);
        return ValueTask.FromResult(0L);
    }
}
