using System.Data;
using System.Data.Common;
using System.Net;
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
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.AddChannelMembers
{
    public sealed class AddChannelMembersCommandHandler(
        ChatDbContext db, ICurrentUser currentUser, IHubContext<AppHub> hub)
        : ICommandHandler<AddChannelMembersCommand, Unit>
    {
        private readonly IUserService? directory;

        public AddChannelMembersCommandHandler(
            ChatDbContext db, ICurrentUser currentUser, IHubContext<AppHub> hub, IUserService directory)
            : this(db, currentUser, hub) => this.directory = directory;

        public async ValueTask<Unit> Handle(AddChannelMembersCommand cmd, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(cmd);
            var action = new ChatAction(db, currentUser, hub, cancellationToken);
            var joined = await action.PersistAsync(async ct =>
            {
                var channel = await action.ChannelAsync(cmd.ChannelId, ct).ConfigureAwait(false);
                var caller = ChannelAuthorization.RequireMember(channel, action.UserId);
                if (channel.IsPrivate && caller.Role != ChannelMemberRole.Admin)
                {
                    throw new ForbiddenException().Localized<ChatResources>("Chat.OnlyAdminsCanAddMembersToPrivateChannel");
                }

                var current = channel.Members.Select(m => m.UserId);
                var additions = ChatAction.Recipients(cmd.UserIds).Except(current, StringComparer.Ordinal).ToArray();
                await action.CheckUsersAsync(additions, directory, ct).ConfigureAwait(false);
                foreach (var userId in additions)
                {
                    channel.AddMember(userId, action.UserId);
                }

                return additions;
            }, cancellationToken).ConfigureAwait(false);

            foreach (var userId in joined)
            {
                await action.ChannelAudience(cmd.ChannelId).SendAsync("ChatChannelMemberAdded",
                    new { channelId = cmd.ChannelId, userId }, cancellationToken).ConfigureAwait(false);
                await action.UserAudience(userId).SendAsync("ChatChannelAdded",
                    new { channelId = cmd.ChannelId }, cancellationToken).ConfigureAwait(false);
            }

            return default;
        }
    }
}

namespace GhaylStack.Modules.Chat.Features.v1
{
    // A single command owns the Chat unit of work. Only materialized results leave its transaction.
    internal sealed class ChatAction
    {
        private readonly ChatDbContext db;
        private readonly IHubContext<AppHub> hub;

        internal ChatAction(ChatDbContext db, ICurrentUser currentUser, IHubContext<AppHub> hub,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(currentUser);
            var principal = currentUser.GetUserId();
            if (principal == Guid.Empty || !currentUser.IsAuthenticated())
            {
                throw new UnauthorizedException().Localized<SharedResources>("Error.NoCurrentUser");
            }

            var tenant = db.TenantInfo?.Id;
            if (string.IsNullOrWhiteSpace(tenant) ||
                !string.Equals(tenant, currentUser.GetTenant(), StringComparison.Ordinal))
            {
                throw Forbidden();
            }

            this.db = db;
            this.hub = hub;
            TenantId = tenant;
            UserId = principal.ToString("D");
        }

        internal string TenantId { get; }
        internal string UserId { get; }

        internal IQueryable<Message> Messages =>
            db.Messages.Where(m => EF.Property<string>(m, nameof(TenantId)) == TenantId);

        internal IQueryable<ChatChannel> Channels =>
            db.Channels.Where(c => !c.IsDeleted && EF.Property<string>(c, nameof(TenantId)) == TenantId);

        internal IClientProxy ChannelAudience(Guid id) => hub.Clients.Group(RealtimeGroups.Channel(TenantId, id));
        internal IClientProxy UserAudience(string id) => hub.Clients.Group(RealtimeGroups.User(TenantId, id));

        internal static CustomException Forbidden() =>
            new ForbiddenException().Localized<SharedResources>("Error.Forbidden");

        internal static CustomException BadInput() =>
            new CustomException("Error.BadRequest", errors: null, statusCode: HttpStatusCode.BadRequest)
                .Localized<SharedResources>("Error.BadRequest");

        internal static CustomException InvalidMessage(string key) =>
            new CustomException(key, errors: null, statusCode: HttpStatusCode.BadRequest).Localized<ChatResources>(key);

        internal static string[] Recipients(IReadOnlyList<string>? ids)
        {
            if (ids is not { Count: > 0 } ||
                ids.Any(id => string.IsNullOrWhiteSpace(id) || id.Contains(':', StringComparison.Ordinal)))
            {
                throw BadInput();
            }

            return ids.Distinct(StringComparer.Ordinal).ToArray();
        }

        internal async Task CheckUsersAsync(string[] ids, IUserService? directory, CancellationToken cancellationToken)
        {
            foreach (var id in ids)
            {
                // Existing direct callers may use the original constructor. Resolve only from this request's scope.
                directory ??= db.GetService<IUserService>();
                var user = await directory.GetAsync(id, cancellationToken).ConfigureAwait(false);
                if (user is not { IsActive: true } || !string.Equals(id, user.Id, StringComparison.Ordinal))
                {
                    throw Forbidden();
                }
            }
        }

        internal async Task<ChatChannel> ChannelAsync(Guid channelId, CancellationToken cancellationToken) =>
            await Channels.AsTracking().Include(c => c.Members)
                .SingleOrDefaultAsync(c => c.Id == channelId, cancellationToken).ConfigureAwait(false)
            ?? throw ChannelAuthorization.MissingChannel();

        internal async Task<Message> MemberMessageAsync(Guid messageId, CancellationToken cancellationToken)
        {
            // Check the owner first so a denied actor never loads the message contents or its attachments.
            var owner = await Channels.AsNoTracking().Include(c => c.Members.Where(m => m.UserId == UserId))
                .SingleOrDefaultAsync(c => Messages.Any(m => m.Id == messageId && m.ChannelId == c.Id),
                    cancellationToken).ConfigureAwait(false) ?? throw MissingMessage();
            ChannelAuthorization.RequireMember(owner, UserId);
            return await Messages.AsTracking().Include(m => m.Attachments).Include(m => m.Reactions)
                .AsSplitQuery().SingleOrDefaultAsync(m => m.Id == messageId && m.ChannelId == owner.Id,
                    cancellationToken).ConfigureAwait(false) ?? throw MissingMessage();
        }

        internal async Task<T> PersistAsync<T>(Func<CancellationToken, Task<T>> operation,
            CancellationToken cancellationToken)
        {
            if (db.ChangeTracker.HasChanges())
            {
                throw new InvalidOperationException("A chat command requires a clean unit of work.");
            }

            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
            {
                var retries = 0;
                while (true)
                {
                    try
                    {
                        return await AttemptAsync(operation, ct).ConfigureAwait(false);
                    }
                    catch (Exception error) when (retries < 2 && CanReplay(error))
                    {
                        // No committed write. Read membership again and let the aggregate decide on replay.
                        retries++;
                        ct.ThrowIfCancellationRequested();
                    }
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        private static CustomException MissingMessage() =>
            new NotFoundException().Localized<ChatResources>("Chat.MessageNotFound");

        private static bool CanReplay(Exception error) =>
            error is DbUpdateConcurrencyException ||
            error.GetBaseException() is DbException { SqlState: "40001" or "40P01" or "23505" };

        private async Task<T> AttemptAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
        {
            // Never reuse a tracked membership snapshot from a previous request or failed save.
            db.ChangeTracker.Clear();
            try
            {
                if (!db.Database.IsRelational())
                {
                    return await SaveAsync(operation, cancellationToken).ConfigureAwait(false);
                }

                var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                    .ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    var result = await SaveAsync(operation, cancellationToken).ConfigureAwait(false);
                    // Once saved, complete the commit before observing request cancellation again.
                    await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                    return result;
                }
            }
            catch
            {
                db.ChangeTracker.Clear();
                throw;
            }
        }

        private async Task<T> SaveAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
        {
            var result = await operation(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (db.ChangeTracker.HasChanges())
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            return result;
        }
    }
}
