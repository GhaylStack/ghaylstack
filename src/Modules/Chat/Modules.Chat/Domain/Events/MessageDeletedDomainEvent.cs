using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Chat.Domain.Events;

/// <summary>The author identifies the original sender even when a moderator deleted the message.</summary>
public sealed record MessageDeletedDomainEvent(
    Guid ChannelId,
    Guid MessageId,
    string AuthorUserId,
    Guid EventId,
    DateTimeOffset OccurredOnUtc)
    : DomainEvent(EventId, OccurredOnUtc)
{
    protected override bool PrintMembers(StringBuilder builder) => false;
}
