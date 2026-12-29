using System.Collections.ObjectModel;
using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Domain;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Chat.Features.v1.Internal;

internal static class ChatQueries
{
    internal static IQueryable<ChatChannel> ForMember(this IQueryable<ChatChannel> channels, string userId) =>
        channels.Where(channel => channel.Members.Any(member => member.UserId == userId));

    internal static IQueryable<ChatChannel> ActivityPage(this IQueryable<ChatChannel> channels, int page, int size)
    {
        var limit = Math.Clamp(size, 1, 200);
        var offset = PaginationExtensions.GetOffset(Math.Max(page, 1), limit);
        return channels.OrderByDescending(c => c.LastMessageAtUtc ?? c.CreatedAtUtc)
            .ThenByDescending(c => c.Id)
            .Skip(offset).Take(limit);
    }

    internal static async Task<ReadOnlyCollection<ChannelDto>> WithUnreadCountsAsync(
        this IQueryable<ChatChannel> channels,
        ChatDbContext db,
        string userId,
        CancellationToken cancellationToken)
    {
        // Count in the database, including replies and the reader's own messages.
        // A public visitor without a matching member row has zero unread messages.
        var rows = await channels.AsNoTracking().Select(channel => new
        {
            Channel = channel,
            Unread = channel.Members
                .Where(member => member.UserId == userId)
                .Select(member => db.Messages.Count(message =>
                    message.ChannelId == member.ChannelId && message.DeletedAtUtc == null
                    && (member.LastReadMessageId == null || message.Id.CompareTo(member.LastReadMessageId.Value) > 0)))
                .FirstOrDefault()
        }).ToListAsync(cancellationToken).ConfigureAwait(false);

        return rows.ConvertAll(row => row.Channel.ToDto(row.Unread)).AsReadOnly();
    }

    internal static IQueryable<Message> InChannel(this ChatDbContext db, Guid channelId, string userId)
    {
        var visibleChannels = db.Channels.ForMember(userId);
        return db.Messages.AsNoTracking().Where(message => message.ChannelId == channelId
            && visibleChannels.Any(c => c.Id == message.ChannelId));
    }

    internal static IQueryable<Message> BeforePage(this IQueryable<Message> messages, Guid? before, int size)
    {
        if (before is Guid cursor)
        {
            messages = messages.Where(message => message.Id.CompareTo(cursor) < 0);
        }

        return messages.OrderByDescending(message => message.Id).Take(size);
    }

    internal static async Task<ReadOnlyCollection<MessageDto>> ReadMessagesAsync(
        this IQueryable<Message> messages,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        var rows = await messages.IgnoreAutoIncludes()
            .Include(message => message.Attachments)
            .Include(message => message.Reactions)
            .AsSplitQuery()
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var mapped = rows.ConvertAll(message => message.ToDto());
        var result = await ChatAttachmentUrls.ResolveAsync(mapped, mediator, cancellationToken).ConfigureAwait(false);
        return result.AsReadOnly();
    }
}
