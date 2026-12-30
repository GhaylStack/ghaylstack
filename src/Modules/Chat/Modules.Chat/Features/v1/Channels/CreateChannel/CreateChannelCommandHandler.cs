using GhaylStack.Framework.Core.Context;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Domain;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using Mediator;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.CreateChannel;

public sealed class CreateChannelCommandHandler(ChatDbContext db, ICurrentUser currentUser)
    : ICommandHandler<CreateChannelCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateChannelCommand cmd, CancellationToken cancellationToken)
    {
        var channel = CreateForCaller(cmd, currentUser, cancellationToken);
        await TrackAndSaveAsync(db, channel, cancellationToken).ConfigureAwait(false);
        return channel.Id;
    }

    private static ChatChannel CreateForCaller(
        CreateChannelCommand cmd,
        ICurrentUser caller,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var creator = ChannelAuthorization.CallerId(caller);
        cancellationToken.ThrowIfCancellationRequested();

        return ChatChannel.CreateChannel(
            name: cmd.Name,
            description: cmd.Description,
            isPrivate: cmd.IsPrivate,
            creatorUserId: creator);
    }

    private static Task TrackAndSaveAsync(
        ChatDbContext context,
        ChatChannel channel,
        CancellationToken cancellationToken)
    {
        context.Channels.Add(channel);

        // The affected row count covers all pending work in this scope.
        return context.SaveChangesAsync(cancellationToken);
    }
}
