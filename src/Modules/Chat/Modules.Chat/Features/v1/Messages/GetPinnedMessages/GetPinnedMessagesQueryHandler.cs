using System.Collections.ObjectModel;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.GetPinnedMessages;

public sealed class GetPinnedMessagesQueryHandler(ChatDbContext db, ICurrentUser currentUser, IMediator mediator)
    : IQueryHandler<GetPinnedMessagesQuery, ReadOnlyCollection<MessageDto>>
{
    public async ValueTask<ReadOnlyCollection<MessageDto>> Handle(
        GetPinnedMessagesQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var caller = ChannelAuthorization.CallerId(currentUser);
        if (!await db.Channels.ForMember(caller).AnyAsync(c => c.Id == query.ChannelId, cancellationToken)
            .ConfigureAwait(false))
        {
            throw ChannelAuthorization.MissingChannel();
        }

        return await db.InChannel(query.ChannelId, caller)
            .Where(message => message.IsPinned)
            .OrderByDescending(message => message.PinnedAtUtc)
            .ThenByDescending(message => message.Id)
            .ReadMessagesAsync(mediator, cancellationToken).ConfigureAwait(false);
    }
}
