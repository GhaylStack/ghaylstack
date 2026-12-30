using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Domain;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using GhaylStack.Modules.Chat.Localization;
using GhaylStack.Modules.Identity.Contracts.Services;
using Mediator;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.FindOrCreateDm;

public sealed class FindOrCreateDmCommandHandler(ChatDbContext db, IHubContext<AppHub> hub, ICurrentUser currentUser)
    : ICommandHandler<FindOrCreateDmCommand, Guid>
{
    private readonly IUserService? directory;

    public FindOrCreateDmCommandHandler(ChatDbContext db, IHubContext<AppHub> hub,
        ICurrentUser currentUser, IUserService directory)
        : this(db, hub, currentUser) => this.directory = directory;

    public async ValueTask<Guid> Handle(FindOrCreateDmCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var action = new ChatAction(db, currentUser, hub, cancellationToken);
        var recipients = ChatAction.Recipients(cmd.UserIds);
        if (recipients.Contains(action.UserId, StringComparer.Ordinal))
        {
            throw ChatAction.BadInput("Chat.CannotDmYourself").Localized<ChatResources>("Chat.CannotDmYourself");
        }

        var result = await action.PersistAsync(async ct =>
        {
            await action.CheckUsersAsync(recipients, directory, ct).ConfigureAwait(false);
            ChatChannel channel;
            if (recipients.Length == 1)
            {
                var peer = recipients[0];
                var key = string.CompareOrdinal(peer, action.UserId) < 0
                    ? $"{peer}:{action.UserId}" : $"{action.UserId}:{peer}";
                var existing = await action.Channels.AsNoTracking().Include(c => c.Members)
                    .SingleOrDefaultAsync(c => c.Type == ChannelType.DirectMessage && c.DirectKey == key, ct)
                    .ConfigureAwait(false);
                if (existing is not null)
                {
                    ChannelAuthorization.RequireMember(existing, action.UserId);
                    if (existing.Members.Count != 2 || !existing.Members.Any(m => m.UserId == peer))
                    {
                        throw new ForbiddenException().Localized<SharedResources>("Error.Forbidden");
                    }

                    return (existing.Id, Created: false);
                }

                channel = ChatChannel.CreateDirect(action.UserId, peer);
            }
            else
            {
                channel = ChatChannel.CreateGroupDm([action.UserId, .. recipients], action.UserId);
            }

            db.Channels.Add(channel);
            return (channel.Id, Created: true);
        }, cancellationToken).ConfigureAwait(false);

        if (result.Created)
        {
            foreach (var userId in recipients)
            {
                await action.UserAudience(userId).SendAsync("ChatChannelAdded",
                    new { channelId = result.Id }, cancellationToken).ConfigureAwait(false);
            }
        }

        return result.Id;
    }
}
