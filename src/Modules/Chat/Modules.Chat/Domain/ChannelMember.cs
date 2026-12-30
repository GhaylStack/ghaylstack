using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;

namespace GhaylStack.Modules.Chat.Domain;

public sealed class ChannelMember : BaseEntity<Guid>
{
    private ChannelMember() => UserId = string.Empty;

    public Guid ChannelId { get; private set; }
    public string UserId { get; private set; }
    public ChannelMemberRole Role { get; private set; }
    public DateTime JoinedAtUtc { get; private set; }
    public Guid? LastReadMessageId { get; private set; }

    internal static ChannelMember Create(Guid channelId, string userId, ChannelMemberRole role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        return new ChannelMember
        {
            ChannelId = channelId,
            UserId = userId,
            Role = role,
            Id = Guid.CreateVersion7(),
            JoinedAtUtc = DateTime.UtcNow
        };
    }

    // The read handler compares message timestamps before updating this marker.
    internal void MarkRead(Guid messageId) => LastReadMessageId = messageId;

    internal void Promote(ChannelMemberRole role) => Role = role;
}
