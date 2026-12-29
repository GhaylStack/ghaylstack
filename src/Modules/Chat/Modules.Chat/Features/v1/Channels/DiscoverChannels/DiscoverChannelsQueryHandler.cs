using System.Collections.ObjectModel;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.DiscoverChannels;

public sealed class DiscoverChannelsQueryHandler(ChatDbContext db, ICurrentUser currentUser)
    : IQueryHandler<DiscoverChannelsQuery, ReadOnlyCollection<ChannelDto>>
{
    public async ValueTask<ReadOnlyCollection<ChannelDto>> Handle(DiscoverChannelsQuery q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var caller = ChannelAuthorization.CallerId(currentUser);
        var channels = db.Channels.AsNoTracking().Where(channel =>
            !channel.IsPrivate && channel.Type == ChannelType.Channel
            && !channel.Members.Any(member => member.UserId == caller));

        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var pattern = $"%{q.Search.Trim()}%";
            channels = db.Database.IsNpgsql()
                ? channels.Where(c => EF.Functions.ILike(c.Name!, pattern) || EF.Functions.ILike(c.Slug!, pattern))
                : channels.Where(c => EF.Functions.Like(c.Name, pattern) || EF.Functions.Like(c.Slug, pattern));
        }

        var page = await channels.ActivityPage(q.Page, q.PageSize)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return page.ConvertAll(channel => channel.ToDto()).AsReadOnly();
    }
}
