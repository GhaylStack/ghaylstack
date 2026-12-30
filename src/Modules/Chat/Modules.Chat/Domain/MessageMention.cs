using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Chat.Domain;

public sealed class MessageMention : BaseEntity<Guid>
{
    private MessageMention()
    {
        MentionedUserId = string.Empty;
    }

    private MessageMention(Guid messageId, string mentionedUserId, int startIndex, int length)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mentionedUserId);

        Id = Guid.CreateVersion7();
        MessageId = messageId;
        MentionedUserId = mentionedUserId;
        StartIndex = startIndex;
        Length = length;
    }

    public Guid MessageId { get; private set; }
    public string MentionedUserId { get; private set; }
    public int StartIndex { get; private set; }
    public int Length { get; private set; }

    /// <summary>Captures the span as supplied by the containing message's parser.</summary>
    internal static MessageMention Create(Guid messageId, string mentionedUserId, int startIndex, int length)
    {
        return new MessageMention(messageId, mentionedUserId, startIndex, length);
    }
}
