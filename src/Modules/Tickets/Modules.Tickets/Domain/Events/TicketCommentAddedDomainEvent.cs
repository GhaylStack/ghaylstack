using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Tickets.Domain.Events;

/// <summary>Identifies a comment and its author. Readers must check ticket access before fetching text.</summary>
public sealed record TicketCommentAddedDomainEvent(
    Guid TicketId,
    Guid CommentId,
    Guid AuthorUserId,
    Guid EventId,
    DateTimeOffset OccurredOnUtc)
    : DomainEvent(EventId, OccurredOnUtc)
{
    protected override bool PrintMembers(StringBuilder builder) => false;
}
