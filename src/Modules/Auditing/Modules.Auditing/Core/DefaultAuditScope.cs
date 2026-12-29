using GhaylStack.Modules.Auditing.Contracts;

namespace GhaylStack.Modules.Auditing;

public sealed record DefaultAuditScope(
    string? TenantId,
    string? UserId,
    string? UserName,
    string? TraceId,
    string? SpanId,
    string? CorrelationId,
    string? RequestId,
    string? Source,
    AuditTag Tags) : IAuditScope
{
    public IAuditScope WithTags(AuditTag tags) => this with { Tags = Tags | tags };

    public IAuditScope WithProperties(
        string? tenantId = null,
        string? userId = null,
        string? userName = null,
        string? traceId = null,
        string? spanId = null,
        string? correlationId = null,
        string? requestId = null,
        string? source = null,
        AuditTag? tags = null) =>
        new DefaultAuditScope(
            tenantId ?? TenantId,
            userId ?? UserId,
            userName ?? UserName,
            traceId ?? TraceId,
            spanId ?? SpanId,
            correlationId ?? CorrelationId,
            requestId ?? RequestId,
            source ?? Source,
            tags ?? Tags);
}
