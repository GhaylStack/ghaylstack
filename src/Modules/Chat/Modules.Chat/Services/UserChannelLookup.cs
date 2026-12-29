using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Chat.Services;

public sealed class UserChannelLookup(ChatDbContext db) : IUserChannelLookup
{
    public async ValueTask<IReadOnlyList<Guid>> ListMyChannelIdsAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(userId))
        {
            return [];
        }

        return await db.Channels.ForMember(userId)
            .Select(c => c.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
    }
}
