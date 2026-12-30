using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Chat.Domain.Events;

/// <summary>Identifies the user who pinned the message, which may belong to another author.</summary>
public sealed record MessagePinnedDomainEvent(
    Guid ChannelId,
    Guid MessageId,
    string PinnedByUserId,
    Guid EventId,
    DateTimeOffset OccurredOnUtc)
    : DomainEvent(EventId, OccurredOnUtc)
{
    protected override bool PrintMembers(StringBuilder builder) => false;
}
