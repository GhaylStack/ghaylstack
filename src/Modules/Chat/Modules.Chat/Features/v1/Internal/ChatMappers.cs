using System;
using System.Collections.Generic;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Domain;

namespace GhaylStack.Modules.Chat.Features.v1.Internal;

internal static class ChatMappers
{
    public static ChannelMemberDto ToDto(this ChannelMember m) =>
        new(
            Id: m.Id,
            UserId: m.UserId,
            Role: m.Role,
            JoinedAtUtc: m.JoinedAtUtc,
            LastReadMessageId: m.LastReadMessageId);

    public static ChannelDto ToDto(this ChatChannel c, int unreadCount = 0) =>
        new(
            Id: c.Id,
            Type: c.Type,
            Name: c.Name,
            Slug: c.Slug,
            Description: c.Description,
            IsPrivate: c.IsPrivate,
            CreatedByUserId: c.CreatedByUserId,
            CreatedAtUtc: c.CreatedAtUtc,
            UpdatedAtUtc: c.UpdatedAtUtc,
            LastMessageAtUtc: c.LastMessageAtUtc,
            UnreadCount: unreadCount,
            Members: Snapshot(c.Members, static member => member.ToDto()));

    public static MessageAttachmentDto ToDto(this MessageAttachment a) =>
        new(
            Id: a.Id,
            FileAssetId: a.FileAssetId,
            Url: a.Url,
            ContentType: a.ContentType,
            OriginalFileName: a.OriginalFileName,
            SizeBytes: a.SizeBytes);

    public static MessageReactionDto ToDto(this MessageReaction r) =>
        new(
            Id: r.Id,
            MessageId: r.MessageId,
            UserId: r.UserId,
            Emoji: r.Emoji,
            CreatedAtUtc: r.CreatedAtUtc);

    public static MessageDto ToDto(this Message m) =>
        new(
            Id: m.Id,
            ChannelId: m.ChannelId,
            AuthorUserId: m.AuthorUserId,
            Body: m.Body,
            ParentMessageId: m.ParentMessageId,
            ReplyCount: m.ReplyCount,
            EditedAtUtc: m.EditedAtUtc,
            DeletedAtUtc: m.DeletedAtUtc,
            CreatedAtUtc: m.CreatedAtUtc,
            Attachments: Snapshot(m.Attachments, static attachment => attachment.ToDto()),
            Reactions: Snapshot(m.Reactions, static reaction => reaction.ToDto()),
            IsPinned: m.IsPinned,
            PinnedByUserId: m.PinnedByUserId,
            PinnedAtUtc: m.PinnedAtUtc);

    private static TView[] Snapshot<TItem, TView>(IReadOnlyCollection<TItem> items, Func<TItem, TView> project)
    {
        var count = items.Count;
        if (count == 0)
        {
            return [];
        }

        var views = new TView[count];
        var index = 0;
        foreach (var item in items)
        {
            views[index++] = project(item);
        }

        return views;
    }
}
