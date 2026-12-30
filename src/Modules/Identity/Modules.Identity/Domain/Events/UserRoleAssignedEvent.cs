using System.Collections.Immutable;
using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Identity.Domain.Events;

/// <summary>Keeps the names in assignment order, including repeated roles.</summary>
public sealed record UserRoleAssignedEvent(
    Guid EventId,
    DateTimeOffset OccurredOnUtc,
    string UserId,
    IReadOnlyList<string> AssignedRoles,
    string? CorrelationId = null,
    string? TenantId = null)
    : DomainEvent(EventId, OccurredOnUtc, CorrelationId, TenantId)
{
    // Both deserialization and a record copy can supply a caller-owned mutable list.
    public IReadOnlyList<string> AssignedRoles
    {
        get;
        init => field = value.ToImmutableList();
    } = AssignedRoles.ToImmutableList();

    public static UserRoleAssignedEvent Create(
        string userId,
        IEnumerable<string> assignedRoles,
        string? correlationId = null,
        string? tenantId = null)
    {
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(assignedRoles);

        var snapshot = assignedRoles.ToImmutableList();
        return new(Guid.NewGuid(), DateTimeOffset.UtcNow, userId, snapshot, correlationId, tenantId);
    }

    protected override bool PrintMembers(StringBuilder builder) => false;
}
