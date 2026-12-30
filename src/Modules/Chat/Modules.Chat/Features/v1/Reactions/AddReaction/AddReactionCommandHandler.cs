using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Data;
using Mediator;
using Microsoft.AspNetCore.SignalR;

namespace GhaylStack.Modules.Chat.Features.v1.Reactions.AddReaction;

public sealed class AddReactionCommandHandler(ChatDbContext db, ICurrentUser currentUser, IHubContext<AppHub> hub)
    : ICommandHandler<AddReactionCommand, Unit>
{
    public async ValueTask<Unit> Handle(AddReactionCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var action = new ChatAction(db, currentUser, hub, cancellationToken);
        if (string.IsNullOrWhiteSpace(cmd.Emoji))
        {
            throw ChatAction.BadInput().Localized<SharedResources>("Error.BadRequest");
        }

        var change = await action.PersistAsync(async ct =>
        {
            var message = await action.MemberMessageAsync(cmd.MessageId, ct).ConfigureAwait(false);
            var reaction = message.AddReaction(action.UserId, cmd.Emoji.Trim());
            return (message.ChannelId, reaction?.Emoji);
        }, cancellationToken).ConfigureAwait(false);

        if (change.Emoji is not null)
        {
            await action.ChannelAudience(change.ChannelId).SendAsync("ChatReactionChanged",
                new
                {
                    channelId = change.ChannelId,
                    messageId = cmd.MessageId,
                    userId = action.UserId,
                    emoji = change.Emoji,
                    kind = "added"
                }, cancellationToken).ConfigureAwait(false);
        }

        return default;
    }
}
