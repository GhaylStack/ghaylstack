using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Chat.Domain;

public sealed class MessageMention : BaseEntity<Guid>
{
    private MessageMention() { }

    public Guid MessageId { get; private set; }
    public string MentionedUserId { get; private set; } = string.Empty;
    public int StartIndex { get; private set; }
    public int Length { get; private set; }

    internal static MessageMention Create(Guid messageId, string mentionedUserId, int startIndex, int length)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mentionedUserId);
        return new MessageMention
        {
            Id = Guid.CreateVersion7(),
            MessageId = messageId,
            MentionedUserId = mentionedUserId,
            StartIndex = startIndex,
            Length = length
        };
    }
}
