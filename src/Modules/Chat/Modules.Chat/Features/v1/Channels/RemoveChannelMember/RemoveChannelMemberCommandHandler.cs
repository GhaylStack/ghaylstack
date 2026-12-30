using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using Mediator;
using Microsoft.AspNetCore.SignalR;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.RemoveChannelMember;

public sealed class RemoveChannelMemberCommandHandler(
    ChatDbContext db, ICurrentUser currentUser, IHubContext<AppHub> hub, IRealtimeMembershipRevoker memberships)
    : ICommandHandler<RemoveChannelMemberCommand, Unit>
{
    public async ValueTask<Unit> Handle(RemoveChannelMemberCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var action = new ChatAction(db, currentUser, hub, cancellationToken);
        var changed = await action.PersistAsync(async ct =>
        {
            var channel = await action.ChannelAsync(cmd.ChannelId, ct).ConfigureAwait(false);
            if (string.Equals(cmd.UserId, action.UserId, StringComparison.Ordinal))
            {
                ChannelAuthorization.RequireMember(channel, action.UserId);
            }
            else
            {
                ChannelAuthorization.RequireAdmin(channel, action.UserId);
            }

            if (string.IsNullOrWhiteSpace(cmd.UserId))
            {
                throw ChatAction.BadInput().Localized<SharedResources>("Error.BadRequest");
            }

            if (!channel.Members.Any(m => m.UserId == cmd.UserId))
            {
                return false;
            }

            channel.RemoveMember(cmd.UserId, action.UserId);
            return true;
        }, cancellationToken).ConfigureAwait(false);

        // An admin replay must also repair a prior disconnect failure. Do not publish until it succeeds.
        await RevokeAsync(action.TenantId, cmd).ConfigureAwait(false);
        if (changed)
        {
            await action.ChannelAudience(cmd.ChannelId).SendAsync("ChatChannelMemberRemoved",
                new { channelId = cmd.ChannelId, userId = cmd.UserId }, CancellationToken.None).ConfigureAwait(false);
            await action.UserAudience(cmd.UserId).SendAsync("ChatChannelRemoved",
                new { channelId = cmd.ChannelId }, CancellationToken.None).ConfigureAwait(false);
        }

        return default;
    }

    private async Task RevokeAsync(string tenant, RemoveChannelMemberCommand cmd)
    {
        var attempts = 0;
        while (true)
        {
            attempts++;
            try
            {
                await memberships.RemoveAsync(tenant, cmd.ChannelId, cmd.UserId, CancellationToken.None)
                    .ConfigureAwait(false);
                return;
            }
            catch (Exception failure) when (attempts < 3 && failure is IOException or TimeoutException or
                InvalidOperationException or OperationCanceledException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(25 * attempts), CancellationToken.None).ConfigureAwait(false);
            }
        }
    }
}
