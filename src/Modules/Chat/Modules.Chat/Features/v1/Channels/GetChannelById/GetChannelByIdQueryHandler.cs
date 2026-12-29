using GhaylStack.Framework.Core.Context;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using Mediator;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.GetChannelById;

public sealed class GetChannelByIdQueryHandler(ChatDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetChannelByIdQuery, ChannelDto>
{
    public async ValueTask<ChannelDto> Handle(GetChannelByIdQuery q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var caller = ChannelAuthorization.CallerId(currentUser);
        var found = await db.Channels.Where(c => c.Id == q.ChannelId
                && (!c.IsPrivate || c.Members.Any(member => member.UserId == caller)))
            .WithUnreadCountsAsync(db, caller, cancellationToken).ConfigureAwait(false);

        return found.SingleOrDefault() ?? throw ChannelAuthorization.MissingChannel();
    }
}
