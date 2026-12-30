using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Chat.Domain.Events;

/// <summary>The member and the inviting user coincide on a self-join.</summary>
public sealed record ChannelMemberAddedDomainEvent(
    Guid ChannelId,
    string AddedUserId,
    string AddedByUserId,
    Guid EventId,
    DateTimeOffset OccurredOnUtc)
    : DomainEvent(EventId, OccurredOnUtc)
{
    protected override bool PrintMembers(StringBuilder builder) => false;
}
