using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Chat.Domain.Events;

/// <summary>Records who left the channel and who initiated that change.</summary>
public sealed record ChannelMemberRemovedDomainEvent(
    Guid ChannelId,
    string RemovedUserId,
    string RemovedByUserId,
    Guid EventId,
    DateTimeOffset OccurredOnUtc)
    : DomainEvent(EventId, OccurredOnUtc)
{
    protected override bool PrintMembers(StringBuilder builder) => false;
}
