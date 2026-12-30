using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using Mediator;
using Microsoft.AspNetCore.SignalR;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.UnpinMessage;

public sealed class UnpinMessageCommandHandler(ChatDbContext db, ICurrentUser currentUser, IHubContext<AppHub> hub)
    : ICommandHandler<UnpinMessageCommand, Unit>
{
    public async ValueTask<Unit> Handle(UnpinMessageCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var action = new ChatAction(db, currentUser, hub, cancellationToken);
        var changed = await action.PersistAsync(async ct =>
        {
            var message = await action.MemberMessageAsync(cmd.MessageId, ct).ConfigureAwait(false);
            if (!message.IsPinned)
            {
                return null;
            }

            message.Unpin(action.UserId);
            return message;
        }, cancellationToken).ConfigureAwait(false);

        if (changed is not null)
        {
            await action.ChannelAudience(changed.ChannelId).SendAsync("ChatMessageUnpinned",
                ChatMappers.ToDto(changed), cancellationToken).ConfigureAwait(false);
        }

        return default;
    }
}
