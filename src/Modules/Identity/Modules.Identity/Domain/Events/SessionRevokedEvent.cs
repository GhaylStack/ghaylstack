using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Identity.Domain.Events;

/// <summary>Identifies the affected session and, when known, the person who revoked it.</summary>
public sealed record SessionRevokedEvent(
    Guid EventId,
    DateTimeOffset OccurredOnUtc,
    string UserId,
    Guid SessionId,
    string? RevokedBy,
    string? Reason,
    string? CorrelationId = null,
    string? TenantId = null)
    : DomainEvent(EventId, OccurredOnUtc, CorrelationId, TenantId)
{
    public static SessionRevokedEvent Create(
        string userId,
        Guid sessionId,
        string? revokedBy = null,
        string? reason = null,
        string? correlationId = null,
        string? tenantId = null)
    {
        ArgumentNullException.ThrowIfNull(userId);
        return new(Guid.NewGuid(), DateTimeOffset.UtcNow, userId, sessionId, revokedBy, reason, correlationId, tenantId);
    }

    protected override bool PrintMembers(StringBuilder builder) => false;
}
