using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;

namespace GhaylStack.Framework.Quota;

public interface IQuotaGaugeProvider
{
    QuotaResource Resource { get; }
    ValueTask<long> GetCurrentAsync(string tenantId, CancellationToken ct = default);
}

public interface IQuotaService
{
    /// <summary>Evaluate a proposed change and report the usage before the proposal.</summary>
    ValueTask<QuotaCheckResult> CheckAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default);

    /// <summary>Admit and charge a counter atomically. A refusal leaves the counter untouched.</summary>
    ValueTask<QuotaCheckResult> CheckAndRecordAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default);

    /// <summary>Apply a signed adjustment without an admission check. Gauges remain read-only.</summary>
    ValueTask<long> RecordAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct = default);

    ValueTask<long> GetCurrentAsync(
        string tenantId, QuotaResource resource, CancellationToken ct = default);

    ValueTask<long> GetForPeriodAsync(
        string tenantId, QuotaResource resource, int year, int month, CancellationToken ct = default);
}

internal interface IQuotaCounters
{
    ValueTask<long> ReadAsync(QuotaCounter counter, bool forAdmission, CancellationToken ct);
    ValueTask<CounterDecision> ApplyAsync(QuotaCounter counter, long amount, long limit, CancellationToken ct);
}

/// <summary>Shared scoped policy for the two counter backends. Live counts never enter either store.</summary>
internal sealed class QuotaMeter
{
    private readonly IQuotaCounters _counters;
    private readonly QuotaOptions _options;
    private readonly QuotaPlanResolver _resolver;
    private readonly Dictionary<QuotaResource, IQuotaGaugeProvider> _gauges;
    private readonly TimeProvider _clock;
    private readonly IMultiTenantContextAccessor<AppTenantInfo>? _tenantAccessor;

    internal QuotaMeter(
        IQuotaCounters counters,
        QuotaOptions options,
        QuotaPlanResolver planResolver,
        IEnumerable<IQuotaGaugeProvider> gauges,
        TimeProvider timeProvider,
        IMultiTenantContextAccessor<AppTenantInfo>? tenantAccessor)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(planResolver);
        ArgumentNullException.ThrowIfNull(gauges);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _counters = counters;
        _options = options;
        _resolver = planResolver;
        _gauges = gauges.ToDictionary(static gauge => gauge.Resource);
        _clock = timeProvider;
        _tenantAccessor = tenantAccessor;
    }

    internal async ValueTask<QuotaCheckResult> DecideAsync(
        string tenantId, QuotaResource resource, long amount, bool commit, CancellationToken ct)
    {
        ValidateRequest(tenantId, ct);
        var limit = EffectiveLimit(tenantId, resource);
        if (IsGauge(resource))
        {
            var gauge = await GaugeAsync(tenantId, resource, ct).ConfigureAwait(false);
            return Preview(resource, gauge, amount, limit, null);
        }

        var counter = QuotaCounter.Current(tenantId, resource, _clock);
        if (!commit)
        {
            var current = await _counters.ReadAsync(counter, forAdmission: true, ct).ConfigureAwait(false);
            return Preview(resource, current, amount, limit, counter.ResetAtUtc);
        }

        var decision = await _counters.ApplyAsync(counter, amount, limit, ct).ConfigureAwait(false);
        return limit == long.MaxValue
            ? QuotaCheckResult.Unlimited(resource, decision.Usage)
            : new(decision.Accepted, resource, decision.Usage, limit, counter.ResetAtUtc);
    }

    internal async ValueTask<long> AdjustAsync(
        string tenantId, QuotaResource resource, long amount, CancellationToken ct)
    {
        ValidateRequest(tenantId, ct);
        if (IsGauge(resource))
        {
            return await GaugeAsync(tenantId, resource, ct).ConfigureAwait(false);
        }

        var counter = QuotaCounter.Current(tenantId, resource, _clock);
        var result = await _counters.ApplyAsync(counter, amount, long.MaxValue, ct).ConfigureAwait(false);
        return result.Usage;
    }

    internal ValueTask<long> CurrentAsync(string tenantId, QuotaResource resource, CancellationToken ct)
    {
        ValidateRequest(tenantId, ct);
        return IsGauge(resource)
            ? GaugeAsync(tenantId, resource, ct)
            : _counters.ReadAsync(QuotaCounter.Current(tenantId, resource, _clock), forAdmission: false, ct);
    }

    internal ValueTask<long> HistoryAsync(
        string tenantId, QuotaResource resource, int year, int month, CancellationToken ct)
    {
        QuotaPeriodValidator.Validate(year, month);
        if (resource != QuotaResource.ApiCalls)
        {
            return CurrentAsync(tenantId, resource, ct);
        }

        ValidateRequest(tenantId, ct);
        return _counters.ReadAsync(QuotaCounter.Monthly(tenantId, year, month), forAdmission: false, ct);
    }

    private static void ValidateRequest(string tenantId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ct.ThrowIfCancellationRequested();
    }

    private static bool IsGauge(QuotaResource resource)
        => resource is QuotaResource.Users or QuotaResource.ActiveFeatureFlags;

    private ValueTask<long> GaugeAsync(string tenantId, QuotaResource resource, CancellationToken ct)
        => _gauges.TryGetValue(resource, out var gauge)
            ? gauge.GetCurrentAsync(tenantId, ct)
            : ValueTask.FromResult(0L);

    private long EffectiveLimit(string tenantId, QuotaResource resource)
    {
        if (_options.ExemptRootTenant && string.Equals(tenantId, MultitenancyConstants.Root.Id, StringComparison.Ordinal))
        {
            return long.MaxValue;
        }

        var tenant = _tenantAccessor?.MultiTenantContext?.TenantInfo;
        return _resolver.ResolveLimit(
            string.Equals(tenantId, tenant?.Id, StringComparison.Ordinal) ? tenant : null,
            resource);
    }

    private static QuotaCheckResult Preview(
        QuotaResource resource, long current, long amount, long limit, DateTimeOffset? reset)
    {
        var decision = CounterDecision.Propose(current, amount, limit);
        return limit == long.MaxValue
            ? QuotaCheckResult.Unlimited(resource, current)
            : new(decision.Accepted, resource, current, limit, reset);
    }
}
