using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.RestoreChannel;

public sealed class RestoreChannelCommandHandler(ChatDbContext db) : ICommandHandler<RestoreChannelCommand, Unit>
{
    public async ValueTask<Unit> Handle(RestoreChannelCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        if (string.IsNullOrWhiteSpace(db.TenantInfo?.Id))
        {
            throw ChannelAuthorization.MissingChannel();
        }

        // ManageAll is tenant-scoped. Only the archive predicate can be lifted for recovery.
        var channel = await db.Channels.AsTracking().IgnoreQueryFilters([QueryFilters.SoftDelete])
            .SingleOrDefaultAsync(c => c.Id == cmd.ChannelId, cancellationToken).ConfigureAwait(false)
            ?? throw ChannelAuthorization.MissingChannel();

        if (channel.IsDeleted)
        {
            channel.Restore();
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return Unit.Value;
    }
}
