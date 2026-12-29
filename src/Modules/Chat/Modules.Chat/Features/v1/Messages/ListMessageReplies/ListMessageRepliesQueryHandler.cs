using System.Collections.ObjectModel;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using GhaylStack.Modules.Chat.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.ListMessageReplies;

public sealed class ListMessageRepliesQueryHandler(ChatDbContext db, ICurrentUser currentUser, IMediator mediator)
    : IQueryHandler<ListMessageRepliesQuery, ReadOnlyCollection<MessageDto>>
{
    public async ValueTask<ReadOnlyCollection<MessageDto>> Handle(
        ListMessageRepliesQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var caller = ChannelAuthorization.CallerId(currentUser);
        var parent = await (
            from message in db.Messages
            join channel in db.Channels on message.ChannelId equals channel.Id
            where message.Id == query.ParentMessageId
            select new { message.ChannelId, IsMember = channel.Members.Any(m => m.UserId == caller) })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Parent message not found.")
                .Localized<ChatResources>("Chat.ParentMessageNotFound");

        if (!parent.IsMember)
        {
            throw ChannelAuthorization.MissingChannel();
        }

        return await db.InChannel(parent.ChannelId, caller)
            .Where(message => message.ParentMessageId == query.ParentMessageId)
            .BeforePage(query.Before, query.PageSize)
            .ReadMessagesAsync(mediator, cancellationToken).ConfigureAwait(false);
    }
}
