using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Chat.Domain;

public sealed class MessageReaction : BaseEntity<Guid>
{
    private MessageReaction()
    {
    }

    public Guid MessageId { get; private set; }
    public string UserId { get; private set; } = string.Empty;
    public string Emoji { get; private set; } = string.Empty;
    public DateTime CreatedAtUtc { get; private set; }

    internal static MessageReaction Create(Guid messageId, string userId, string emoji)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(emoji);

        return new MessageReaction
        {
            Id = Guid.CreateVersion7(),
            MessageId = messageId,
            UserId = userId,
            Emoji = emoji,
            CreatedAtUtc = DateTime.UtcNow
        };
    }
}
