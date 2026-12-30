using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Identity.Domain.Events;

/// <summary>Records the details supplied at sign-up independently of later email confirmation.</summary>
public sealed record UserRegisteredEvent(
    Guid EventId,
    DateTimeOffset OccurredOnUtc,
    string UserId,
    string Email,
    string? FirstName,
    string? LastName,
    string? CorrelationId = null,
    string? TenantId = null)
    : DomainEvent(EventId, OccurredOnUtc, CorrelationId, TenantId)
{
    public static UserRegisteredEvent Create(
        string userId,
        string email,
        string? firstName = null,
        string? lastName = null,
        string? correlationId = null,
        string? tenantId = null)
    {
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(email);
        return new(Guid.NewGuid(), DateTimeOffset.UtcNow, userId, email, firstName, lastName, correlationId, tenantId);
    }

    protected override bool PrintMembers(StringBuilder builder) => false;
}
