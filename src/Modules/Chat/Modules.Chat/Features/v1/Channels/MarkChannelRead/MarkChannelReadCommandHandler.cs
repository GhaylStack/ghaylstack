using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using GhaylStack.Modules.Chat.Localization;
using Mediator;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.MarkChannelRead;

public sealed class MarkChannelReadCommandHandler(ChatDbContext db, ICurrentUser currentUser, IHubContext<AppHub> hub)
    : ICommandHandler<MarkChannelReadCommand, Unit>
{
    public async ValueTask<Unit> Handle(MarkChannelReadCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var action = new ChatAction(db, currentUser, hub, cancellationToken);
        var changed = await action.PersistAsync(async ct =>
        {
            var channel = await action.ChannelAsync(cmd.ChannelId, ct).ConfigureAwait(false);
            var member = ChannelAuthorization.RequireMember(channel, action.UserId);
            var previousId = member.LastReadMessageId;
            var markers = await action.Messages
                .Where(m => m.ChannelId == cmd.ChannelId && (m.Id == cmd.MessageId || m.Id == previousId))
                .Select(m => new { m.Id, m.CreatedAtUtc })
                .ToListAsync(ct).ConfigureAwait(false);
            var target = markers.SingleOrDefault(m => m.Id == cmd.MessageId)
                ?? throw new NotFoundException().Localized<ChatResources>("Chat.MessageNotFoundInChannel");
            var previous = markers.SingleOrDefault(m => m.Id == previousId);
            if (previous is not null && (previous.CreatedAtUtc > target.CreatedAtUtc ||
                (previous.CreatedAtUtc == target.CreatedAtUtc && previous.Id.CompareTo(target.Id) >= 0)))
            {
                return false;
            }

            channel.MarkRead(action.UserId, target.Id);
            return member.LastReadMessageId == target.Id;
        }, cancellationToken).ConfigureAwait(false);

        if (changed)
        {
            var channelId = cmd.ChannelId;
            var lastReadMessageId = cmd.MessageId;
            await action.UserAudience(action.UserId).SendAsync("ChatChannelRead",
                new { channelId, lastReadMessageId }, cancellationToken).ConfigureAwait(false);
            await action.ChannelAudience(channelId).SendAsync("ChatChannelMemberRead",
                new { channelId, lastReadMessageId, userId = action.UserId }, cancellationToken).ConfigureAwait(false);
        }

        return default;
    }
}
