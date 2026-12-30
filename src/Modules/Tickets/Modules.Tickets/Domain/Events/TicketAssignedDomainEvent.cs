using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Tickets.Domain.Events;

/// <summary>A null previous assignee means the ticket was unassigned. A null new assignee releases it.</summary>
public sealed record TicketAssignedDomainEvent(
    Guid TicketId,
    Guid? PreviousAssigneeUserId,
    Guid? NewAssigneeUserId,
    Guid EventId,
    DateTimeOffset OccurredOnUtc)
    : DomainEvent(EventId, OccurredOnUtc)
{
    protected override bool PrintMembers(StringBuilder builder) => false;
}
