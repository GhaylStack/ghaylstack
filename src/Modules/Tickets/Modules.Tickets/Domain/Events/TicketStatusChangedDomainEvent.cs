using System.Text;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Tickets.Contracts.Dtos;

namespace GhaylStack.Modules.Tickets.Domain.Events;

/// <summary>Preserves the direction of this transition even after a ticket is reopened.</summary>
public sealed record TicketStatusChangedDomainEvent(
    Guid TicketId,
    TicketStatus PreviousStatus,
    TicketStatus NewStatus,
    Guid EventId,
    DateTimeOffset OccurredOnUtc)
    : DomainEvent(EventId, OccurredOnUtc)
{
    protected override bool PrintMembers(StringBuilder builder) => false;
}
