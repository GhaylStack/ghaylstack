using GhaylStack.Framework.Core.Context;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Domain;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using Mediator;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.UpdateChannel;

public sealed class UpdateChannelCommandHandler(ChatDbContext db, ICurrentUser currentUser)
    : ICommandHandler<UpdateChannelCommand, Unit>
{
    public async ValueTask<Unit> Handle(UpdateChannelCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);

        var channel = await LoadForUpdateAsync(cmd.ChannelId, cancellationToken).ConfigureAwait(false);
        ApplyChanges(channel, cmd);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }

    private Task<ChatChannel> LoadForUpdateAsync(Guid channelId, CancellationToken cancellationToken)
    {
        var caller = ChannelAuthorization.CallerId(currentUser);
        return ChannelAuthorization.LoadForAdminAsync(db, channelId, caller, cancellationToken);
    }

    private static void ApplyChanges(ChatChannel channel, UpdateChannelCommand cmd)
    {
        // A rejected name must leave the tracked privacy setting intact.
        channel.Rename(cmd.Name, cmd.Description);
        channel.SetPrivate(cmd.IsPrivate);
    }
}
