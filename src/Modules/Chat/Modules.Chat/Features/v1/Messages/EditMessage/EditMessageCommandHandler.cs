using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using Mediator;
using Microsoft.AspNetCore.SignalR;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.EditMessage;

public sealed class EditMessageCommandHandler(ChatDbContext db, ICurrentUser currentUser, IHubContext<AppHub> hub)
    : ICommandHandler<EditMessageCommand, Unit>
{
    public async ValueTask<Unit> Handle(EditMessageCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var action = new ChatAction(db, currentUser, hub, cancellationToken);
        var edited = await action.PersistAsync(async ct =>
        {
            var message = await action.MemberMessageAsync(cmd.MessageId, ct).ConfigureAwait(false);
            message.Edit(cmd.Body, action.UserId);
            return message;
        }, cancellationToken).ConfigureAwait(false);

        await action.ChannelAudience(edited.ChannelId).SendAsync("ChatMessageEdited",
            ChatMappers.ToDto(edited), cancellationToken).ConfigureAwait(false);
        return default;
    }
}
