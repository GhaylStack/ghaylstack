using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Identity.Domain.Events;

/// <summary>Distinguishes a reset from a routine change without storing any credential material.</summary>
public sealed record PasswordChangedEvent(
    Guid EventId,
    DateTimeOffset OccurredOnUtc,
    string UserId,
    bool WasReset,
    string? CorrelationId = null,
    string? TenantId = null)
    : DomainEvent(EventId, OccurredOnUtc, CorrelationId, TenantId)
{
    public static PasswordChangedEvent Create(
        string userId,
        bool wasReset = false,
        string? correlationId = null,
        string? tenantId = null)
    {
        ArgumentNullException.ThrowIfNull(userId);
        return new(Guid.NewGuid(), DateTimeOffset.UtcNow, userId, wasReset, correlationId, tenantId);
    }

    protected override bool PrintMembers(StringBuilder builder) => false;
}
