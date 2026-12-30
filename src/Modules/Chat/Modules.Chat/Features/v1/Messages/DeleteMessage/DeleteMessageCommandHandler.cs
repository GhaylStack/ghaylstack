using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Modules.Chat.Contracts.Authorization;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Identity.Contracts.Services;
using Mediator;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.DeleteMessage;

public sealed class DeleteMessageCommandHandler(
    ChatDbContext db, ICurrentUser currentUser, IUserPermissionService permissions, IHubContext<AppHub> hub)
    : ICommandHandler<DeleteMessageCommand, Unit>
{
    public async ValueTask<Unit> Handle(DeleteMessageCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var action = new ChatAction(db, currentUser, hub, cancellationToken);
        var channelId = await action.PersistAsync(async ct =>
        {
            var message = await action.MemberMessageAsync(cmd.MessageId, ct).ConfigureAwait(false);
            var moderator = await permissions.HasPermissionAsync(action.UserId, ChatPermissions.Messages.DeleteAny, ct)
                .ConfigureAwait(false);
            if (!moderator && !string.Equals(message.AuthorUserId, action.UserId, StringComparison.Ordinal))
            {
                throw new ForbiddenException().Localized<SharedResources>("Error.Forbidden");
            }

            if (message.DeletedAtUtc.HasValue)
            {
                return (Guid?)null;
            }

            message.SoftDelete(action.UserId, moderator);
            if (message.ParentMessageId is Guid parentId)
            {
                var parent = await action.Messages.AsTracking()
                    .SingleOrDefaultAsync(m => m.ChannelId == message.ChannelId && m.Id == parentId, ct)
                    .ConfigureAwait(false);
                parent?.DecrementReplyCount();
            }

            return message.ChannelId;
        }, cancellationToken).ConfigureAwait(false);

        if (channelId.HasValue)
        {
            await action.ChannelAudience(channelId.Value).SendAsync("ChatMessageDeleted",
                new { channelId = channelId.Value, messageId = cmd.MessageId }, cancellationToken).ConfigureAwait(false);
        }

        return default;
    }
}
