using GhaylStack.Framework.Core.Context;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using Mediator;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.ArchiveChannel;

public sealed class ArchiveChannelCommandHandler(ChatDbContext db, ICurrentUser currentUser)
    : ICommandHandler<ArchiveChannelCommand, Unit>
{
    public async ValueTask<Unit> Handle(ArchiveChannelCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var caller = ChannelAuthorization.CallerId(currentUser);
        var channel = await ChannelAuthorization.LoadForAdminAsync(db, cmd.ChannelId, caller, cancellationToken)
            .ConfigureAwait(false);

        channel.Archive(caller);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
