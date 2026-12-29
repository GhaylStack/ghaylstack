using System.Diagnostics.CodeAnalysis;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Chat.Domain.Events;

namespace GhaylStack.Modules.Chat.Domain;

public sealed class Message : AggregateRoot<Guid>
{
    private readonly List<MessageAttachment> _attachments = [];
    private readonly List<MessageMention> _mentions = [];
    private readonly List<MessageReaction> _reactions = [];

    private Message()
    {
    }

    [SuppressMessage("Design", "CA1034", Justification = "Message.ParsedMention is the published command input type.")]
    public readonly record struct ParsedMention(string MentionedUserId, int StartIndex, int Length);

    public Guid ChannelId { get; private set; }
    public string AuthorUserId { get; private set; } = string.Empty;
    public string? Body { get; private set; }
    public Guid? ParentMessageId { get; private set; }
    public int ReplyCount { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? EditedAtUtc { get; private set; }
    public DateTime? DeletedAtUtc { get; private set; }
    public bool IsPinned { get; private set; }
    public DateTime? PinnedAtUtc { get; private set; }
    public string? PinnedByUserId { get; private set; }
    public IReadOnlyList<MessageAttachment> Attachments => _attachments.AsReadOnly();
    public IReadOnlyList<MessageMention> Mentions => _mentions.AsReadOnly();
    public IReadOnlyList<MessageReaction> Reactions => _reactions.AsReadOnly();

    public static Message Create(
        Guid channelId,
        string authorUserId,
        string? body,
        Guid? parentMessageId = null,
        IReadOnlyList<ParsedMention>? mentions = null)
    {
        if (channelId == Guid.Empty)
        {
            throw new ArgumentException("A message requires a channel.", nameof(channelId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(authorUserId);
        var now = DateTimeOffset.UtcNow;
        Message message = new()
        {
            Id = Guid.CreateVersion7(),
            ChannelId = channelId,
            AuthorUserId = authorUserId,
            Body = string.IsNullOrWhiteSpace(body) ? null : body.Trim(),
            ParentMessageId = parentMessageId,
            CreatedAtUtc = now.UtcDateTime,
        };

        if (mentions is not null)
        {
            foreach (ParsedMention span in mentions)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(span.MentionedUserId);
                message._mentions.Add(MessageMention.Create(
                    message.Id, span.MentionedUserId, span.StartIndex, span.Length));
            }
        }

        message.AddDomainEvent(new MessageCreatedDomainEvent(
            channelId, message.Id, authorUserId, parentMessageId, Guid.CreateVersion7(), now));
        return message;
    }

    public void Edit(string newBody, string editingUserId)
    {
        RequireLive();
        RequireAuthor(editingUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(newBody);
        var now = DateTimeOffset.UtcNow;
        Body = newBody.Trim();
        EditedAtUtc = now.UtcDateTime;
        AddDomainEvent(new MessageEditedDomainEvent(ChannelId, Id, AuthorUserId, Guid.CreateVersion7(), now));
    }

    public void SoftDelete(string deletingUserId, bool isModerator)
    {
        if (DeletedAtUtc.HasValue)
        {
            return;
        }

        if (!isModerator)
        {
            RequireAuthor(deletingUserId);
        }

        var now = DateTimeOffset.UtcNow;
        DeletedAtUtc = now.UtcDateTime;
        Body = null;
        AddDomainEvent(new MessageDeletedDomainEvent(ChannelId, Id, AuthorUserId, Guid.CreateVersion7(), now));
    }

    public MessageAttachment AddAttachment(
        Guid? fileAssetId,
        string url,
        string contentType,
        string fileName,
        long sizeBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        var attachment = MessageAttachment.Create(Id, fileAssetId, url, contentType, fileName, sizeBytes);
        _attachments.Add(attachment);
        return attachment;
    }

    public MessageReaction? AddReaction(string userId, string emoji)
    {
        RequireLive();
        string symbol = ValidateReaction(userId, emoji);
        if (FindReaction(userId, symbol) is not null)
        {
            return null;
        }

        var reaction = MessageReaction.Create(Id, userId, symbol);
        _reactions.Add(reaction);
        return reaction;
    }

    public bool RemoveReaction(string userId, string emoji)
    {
        string symbol = ValidateReaction(userId, emoji);
        var reaction = FindReaction(userId, symbol);
        return reaction is not null && _reactions.Remove(reaction);
    }

    public void Pin(string pinningUserId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pinningUserId);
        RequireLive();
        if (IsPinned && string.Equals(PinnedByUserId, pinningUserId, StringComparison.Ordinal))
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        IsPinned = true;
        PinnedAtUtc = now.UtcDateTime;
        PinnedByUserId = pinningUserId;
        AddDomainEvent(new MessagePinnedDomainEvent(ChannelId, Id, pinningUserId, Guid.CreateVersion7(), now));
    }

    public void Unpin(string unpinningUserId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unpinningUserId);
        if (!IsPinned)
        {
            return;
        }

        IsPinned = false;
        PinnedAtUtc = null;
        PinnedByUserId = null;
        AddDomainEvent(new MessageUnpinnedDomainEvent(
            ChannelId, Id, unpinningUserId, Guid.CreateVersion7(), DateTimeOffset.UtcNow));
    }

    internal void IncrementReplyCount() => ReplyCount++;

    internal void DecrementReplyCount()
    {
        if (ReplyCount > 0)
        {
            ReplyCount--;
        }
    }

    private static string ValidateReaction(string userId, string emoji)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(emoji);
        return emoji.Trim();
    }

    private MessageReaction? FindReaction(string userId, string symbol) => _reactions.Find(reaction =>
        string.Equals(reaction.UserId, userId, StringComparison.Ordinal) &&
        string.Equals(reaction.Emoji, symbol, StringComparison.Ordinal));

    private void RequireLive()
    {
        if (DeletedAtUtc.HasValue)
        {
            throw new InvalidOperationException("The message has been deleted.");
        }
    }

    private void RequireAuthor(string userId)
    {
        if (!string.Equals(AuthorUserId, userId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only the message author may perform this operation.");
        }
    }
}
