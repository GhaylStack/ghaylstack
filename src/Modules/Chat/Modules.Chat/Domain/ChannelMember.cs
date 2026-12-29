using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;

namespace GhaylStack.Modules.Chat.Domain;

public sealed class ChannelMember : BaseEntity<Guid>
{
    private ChannelMember()
    {
    }

    public Guid ChannelId { get; private set; }
    public string UserId { get; private set; } = string.Empty;
    public ChannelMemberRole Role { get; private set; }
    public DateTime JoinedAtUtc { get; private set; }
    public Guid? LastReadMessageId { get; private set; }

    internal static ChannelMember Create(Guid channelId, string userId, ChannelMemberRole role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return new ChannelMember
        {
            Id = Guid.CreateVersion7(),
            ChannelId = channelId,
            UserId = userId,
            JoinedAtUtc = DateTime.UtcNow,
            Role = role
        };
    }

    internal void MarkRead(Guid messageId) => LastReadMessageId = messageId;

    internal void Promote(ChannelMemberRole role) => Role = role;
}
