using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Chat.Services;

public sealed class ChannelMembershipChecker(ChatDbContext db) : IChannelMembershipChecker
{
    public async ValueTask<bool> IsMemberAsync(
        Guid channelId,
        string userId,
        CancellationToken cancellationToken = default) =>
        !string.IsNullOrEmpty(userId)
        && await db.Channels.ForMember(userId)
            .AnyAsync(c => c.Id == channelId, cancellationToken).ConfigureAwait(false);
}
