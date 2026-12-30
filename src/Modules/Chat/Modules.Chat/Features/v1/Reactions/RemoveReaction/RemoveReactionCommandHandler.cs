using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Data;
using Mediator;
using Microsoft.AspNetCore.SignalR;

namespace GhaylStack.Modules.Chat.Features.v1.Reactions.RemoveReaction;

public sealed class RemoveReactionCommandHandler(ChatDbContext db, ICurrentUser currentUser, IHubContext<AppHub> hub)
    : ICommandHandler<RemoveReactionCommand, Unit>
{
    public async ValueTask<Unit> Handle(RemoveReactionCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var action = new ChatAction(db, currentUser, hub, cancellationToken);
        if (string.IsNullOrWhiteSpace(cmd.Emoji))
        {
            throw ChatAction.BadInput().Localized<SharedResources>("Error.BadRequest");
        }

        var emoji = cmd.Emoji.Trim();
        var change = await action.PersistAsync(async ct =>
        {
            var message = await action.MemberMessageAsync(cmd.MessageId, ct).ConfigureAwait(false);
            return (message.ChannelId, Removed: message.RemoveReaction(action.UserId, emoji));
        }, cancellationToken).ConfigureAwait(false);

        if (change.Removed)
        {
            await action.ChannelAudience(change.ChannelId).SendAsync("ChatReactionChanged",
                new
                {
                    channelId = change.ChannelId,
                    messageId = cmd.MessageId,
                    userId = action.UserId,
                    emoji,
                    kind = "removed"
                }, cancellationToken).ConfigureAwait(false);
        }

        return default;
    }
}
