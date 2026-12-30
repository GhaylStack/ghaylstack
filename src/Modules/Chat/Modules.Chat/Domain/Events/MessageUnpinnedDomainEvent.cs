using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Chat.Domain.Events;

/// <summary>Records the user who removed the pin independently of who set it.</summary>
public sealed record MessageUnpinnedDomainEvent(
    Guid ChannelId,
    Guid MessageId,
    string UnpinnedByUserId,
    Guid EventId,
    DateTimeOffset OccurredOnUtc)
    : DomainEvent(EventId, OccurredOnUtc)
{
    protected override bool PrintMembers(StringBuilder builder) => false;
}
