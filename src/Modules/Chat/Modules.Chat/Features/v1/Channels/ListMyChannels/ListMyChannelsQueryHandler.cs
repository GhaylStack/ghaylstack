using System.Collections.ObjectModel;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using Mediator;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.ListMyChannels;

public sealed class ListMyChannelsQueryHandler(ChatDbContext db, ICurrentUser currentUser)
    : IQueryHandler<ListMyChannelsQuery, ReadOnlyCollection<ChannelDto>>
{
    public async ValueTask<ReadOnlyCollection<ChannelDto>> Handle(ListMyChannelsQuery q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var caller = ChannelAuthorization.CallerId(currentUser);
        return await db.Channels.ForMember(caller)
            .ActivityPage(q.Page, q.PageSize)
            .WithUnreadCountsAsync(db, caller, cancellationToken).ConfigureAwait(false);
    }
}
