using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;

namespace GhaylStack.Framework.Quota;

public sealed class InMemoryQuotaService : IQuotaService
{
    private readonly QuotaMeter _meter;

    public InMemoryQuotaService(
        InMemoryQuotaStore store,
        QuotaOptions options,
        QuotaPlanResolver planResolver,
        IEnumerable<IQuotaGaugeProvider> gauges,
        TimeProvider timeProvider,
        IMultiTenantContextAccessor<AppTenantInfo>? tenantAccessor = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _meter = new QuotaMeter(store, options, planResolver, gauges, timeProvider, tenantAccessor);
    }

    public ValueTask<QuotaCheckResult> CheckAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default)
        => _meter.DecideAsync(tenantId, resource, amount, commit: false, ct);

    public ValueTask<QuotaCheckResult> CheckAndRecordAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default)
        => _meter.DecideAsync(tenantId, resource, amount, commit: true, ct);

    public ValueTask<long> RecordAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default)
        => _meter.AdjustAsync(tenantId, resource, amount, ct);

    public ValueTask<long> GetCurrentAsync(
        string tenantId, QuotaResource resource, CancellationToken ct = default)
        => _meter.CurrentAsync(tenantId, resource, ct);

    public ValueTask<long> GetForPeriodAsync(
        string tenantId, QuotaResource resource, int year, int month, CancellationToken ct = default)
        => _meter.HistoryAsync(tenantId, resource, year, month, ct);
}
