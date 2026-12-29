using System.Diagnostics;

namespace GhaylStack.Modules.Auditing.Contracts;

public sealed class AuditEnvelope : IAuditEvent
{
    public AuditEnvelope(
        Guid id,
        DateTime occurredAtUtc,
        DateTime receivedAtUtc,
        AuditEventType eventType,
        AuditSeverity severity,
        string? tenantId,
        string? userId,
        string? userName,
        string? traceId,
        string? spanId,
        string? correlationId,
        string? requestId,
        string? source,
        AuditTag tags,
        object payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var activity = Activity.Current;
        Id = id;
        OccurredAtUtc = occurredAtUtc.ToUniversalTime();
        ReceivedAtUtc = receivedAtUtc.ToUniversalTime();
        EventType = eventType;
        Severity = severity;
        TenantId = tenantId;
        UserId = userId;
        UserName = userName;
        TraceId = traceId ?? activity?.TraceId.ToString();
        SpanId = spanId ?? activity?.SpanId.ToString();
        CorrelationId = correlationId;
        RequestId = requestId;
        Source = source;
        Tags = tags;
        Payload = payload;
    }

    public Guid Id { get; }
    public DateTime OccurredAtUtc { get; }
    public DateTime ReceivedAtUtc { get; }
    public AuditEventType EventType { get; }
    public AuditSeverity Severity { get; }
    public string? TenantId { get; }
    public string? UserId { get; }
    public string? UserName { get; }
    public string? TraceId { get; }
    public string? SpanId { get; }
    public string? CorrelationId { get; }
    public string? RequestId { get; }
    public string? Source { get; }
    public AuditTag Tags { get; }
    public object Payload { get; }
}
