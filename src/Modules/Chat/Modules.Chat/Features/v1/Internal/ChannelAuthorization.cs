using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Domain;
using GhaylStack.Modules.Chat.Localization;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Chat.Features.v1.Internal;

internal static class ChannelAuthorization
{
    public static ChannelMember RequireMember(this ChatChannel channel, string userId) =>
        channel.Members.FirstOrDefault(member =>
            string.Equals(member.UserId, userId, StringComparison.Ordinal)) ?? throw MissingChannel();

    public static ChannelMember RequireAdmin(this ChatChannel channel, string userId)
    {
        var member = channel.RequireMember(userId);
        CheckAdmin(member.Role);
        return member;
    }

    internal static async Task<ChatChannel> LoadForAdminAsync(
        ChatDbContext db,
        Guid channelId,
        string userId,
        CancellationToken cancellationToken)
    {
        // Read the role as a scalar. A tracked member can predate removal or demotion.
        var access = await (
            from channel in db.Channels.AsTracking().IgnoreAutoIncludes()
            where channel.Id == channelId
            from member in channel.Members
            where member.UserId == userId
            select new { Channel = channel, member.Role })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? throw MissingChannel();

        CheckAdmin(access.Role);
        return access.Channel;
    }

    private static void CheckAdmin(ChannelMemberRole role)
    {
        if (role != ChannelMemberRole.Admin)
        {
            throw new ForbiddenException("Channel admin role required.")
                .Localized<ChatResources>("Chat.ChannelAdminRoleRequired");
        }
    }

    internal static CustomException MissingChannel() =>
        new NotFoundException("Channel not found.").Localized<ChatResources>("Chat.ChannelNotFound");

    internal static string CallerId(ICurrentUser user)
    {
        var id = user.GetUserId();
        if (id == Guid.Empty)
        {
            throw new UnauthorizedException("no current user").Localized("Error.NoCurrentUser");
        }

        return id.ToString("D");
    }
}
