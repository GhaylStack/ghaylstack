using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Threading.Channels;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Modules.Auditing;

public sealed class ChannelAuditPublisher : IAuditPublisher
{
    private readonly IHttpContextAccessor _requests;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenants;
    private readonly TimeProvider _clock;
    private readonly Channel<AuditEnvelope> _ordinary;
    private readonly Channel<AuditEnvelope> _security;

    public ChannelAuditPublisher(
        IHttpContextAccessor httpContextAccessor,
        IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
        TimeProvider timeProvider,
        int capacity = 50_000,
        int securityCapacity = 50_000)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(securityCapacity);
        _requests = httpContextAccessor;
        _tenants = tenantAccessor;
        _clock = timeProvider;
        _ordinary = Channel.CreateBounded<AuditEnvelope>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        }, static removed => AuditMeasurements.Dropped.Add(1, AuditMeasurements.Kind(removed)));
        _security = Channel.CreateBounded<AuditEnvelope>(new BoundedChannelOptions(securityCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    }

    public IAuditScope CurrentScope =>
        _requests.HttpContext?.RequestServices?.GetService<IAuditScope>() ?? Audit.EmptyScope;

    internal ChannelReader<AuditEnvelope> Reader => _ordinary.Reader;
    internal ChannelReader<AuditEnvelope> SecurityReader => _security.Reader;

    public ValueTask PublishAsync(IAuditEvent auditEvent, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        var envelope = Snapshot(auditEvent);
        AuditMeasurements.Published.Add(1, AuditMeasurements.Kind(envelope));
        if (envelope.EventType == AuditEventType.Security)
        {
            return _security.Writer.WriteAsync(envelope, ct);
        }

        ct.ThrowIfCancellationRequested();
        if (!_ordinary.Writer.TryWrite(envelope))
        {
            AuditMeasurements.Dropped.Add(1, AuditMeasurements.Kind(envelope));
        }

        return ValueTask.CompletedTask;
    }

    private AuditEnvelope Snapshot(IAuditEvent item)
    {
        var prior = item as AuditEnvelope;
        var scope = CurrentScope;
        var tenant = FirstValue(item.TenantId, scope.TenantId) ?? _tenants.MultiTenantContext?.TenantInfo?.Id;
        string? user = item.UserId;
        string? displayName = item.UserName;
        if (string.IsNullOrWhiteSpace(user) && scope.UserId is { } scopedUser)
        {
            user = scopedUser;
            displayName = scope.UserName ?? displayName;
        }

        var activity = Activity.Current;
        var trace = FirstValue(item.TraceId, activity?.TraceId.ToString());
        var span = FirstValue(item.SpanId, activity?.SpanId.ToString());
        return new AuditEnvelope(prior?.Id ?? Guid.CreateVersion7(), item.OccurredAtUtc,
            prior?.ReceivedAtUtc ?? _clock.GetUtcNow().UtcDateTime,
            item.EventType, item.Severity, tenant, user, displayName, trace, span,
            item.CorrelationId, item.RequestId, item.Source, item.Tags, item.Payload);
    }

    private static string? FirstValue(string? explicitValue, string? fallback)
    {
        if (!string.IsNullOrWhiteSpace(explicitValue))
        {
            return explicitValue;
        }

        return string.IsNullOrWhiteSpace(fallback) ? null : fallback;
    }
}

internal static class AuditMeasurements
{
    private static readonly Meter Meter = new(AuditingTelemetry.MeterName);
    internal static readonly Counter<long> Published = Meter.CreateCounter<long>("ghayl.audit.published");
    internal static readonly Counter<long> Dropped = Meter.CreateCounter<long>("ghayl.audit.dropped");
    internal static readonly Counter<long> Flushed = Meter.CreateCounter<long>("ghayl.audit.flushed");
    internal static readonly Counter<long> FlushFailed = Meter.CreateCounter<long>("ghayl.audit.flush_failed");
    internal static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("ghayl.audit.flush.duration", "ms");
    internal static readonly Counter<long> DeadLettered = Meter.CreateCounter<long>("ghayl.audit.dead_lettered");

    internal static KeyValuePair<string, object?> Kind(AuditEnvelope envelope) =>
        new("event_type", envelope.EventType.ToString());
}
