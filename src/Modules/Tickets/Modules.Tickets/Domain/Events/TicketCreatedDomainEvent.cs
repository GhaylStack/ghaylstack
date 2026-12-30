using System.Text;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Tickets.Contracts.Dtos;

namespace GhaylStack.Modules.Tickets.Domain.Events;

/// <summary>Captures the display number, reporter and optional assignee at submission.</summary>
public sealed record TicketCreatedDomainEvent(
    Guid TicketId,
    string Number,
    string Title,
    TicketPriority Priority,
    Guid ReporterUserId,
    Guid? AssignedToUserId,
    Guid EventId,
    DateTimeOffset OccurredOnUtc)
    : DomainEvent(EventId, OccurredOnUtc)
{
    protected override bool PrintMembers(StringBuilder builder) => false;
}
