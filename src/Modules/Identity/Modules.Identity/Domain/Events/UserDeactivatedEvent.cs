using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Identity.Domain.Events;

/// <summary>Records the account status change. Session revocation has a separate event.</summary>
public sealed record UserDeactivatedEvent(
    Guid EventId,
    DateTimeOffset OccurredOnUtc,
    string UserId,
    string? DeactivatedBy,
    string? Reason,
    string? CorrelationId = null,
    string? TenantId = null)
    : DomainEvent(EventId, OccurredOnUtc, CorrelationId, TenantId)
{
    public static UserDeactivatedEvent Create(
        string userId,
        string? deactivatedBy = null,
        string? reason = null,
        string? correlationId = null,
        string? tenantId = null)
    {
        ArgumentNullException.ThrowIfNull(userId);
        return new(Guid.NewGuid(), DateTimeOffset.UtcNow, userId, deactivatedBy, reason, correlationId, tenantId);
    }

    protected override bool PrintMembers(StringBuilder builder) => false;
}
