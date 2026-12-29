using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace GhaylStack.Framework.Web.Realtime;

[Authorize]
public sealed class AppHub(
    IChannelMembershipChecker membership,
    IDistributedCache cache,
    IUserChannelLookup channels,
    IPresenceTracker presence,
    ILogger<AppHub> logger) : Hub
{
    private static readonly TimeSpan TypingCooldown = TimeSpan.FromSeconds(3);

    // Hub instances are transient. The registration must survive the instance that opened the socket.
    private sealed class Subscription(RealtimeIdentity identity, RealtimeSessions sessions, HubCallerContext caller)
    {
        internal RealtimeIdentity Identity { get; } = identity;
        internal RealtimeSessions Sessions { get; } = sessions;
        internal HubCallerContext Caller { get; } = caller;
        internal bool Registered { get; set; }
    }

    private IServiceProvider? Services => Context.GetHttpContext()?.RequestServices;

    private Subscription? Current => Context.Items.TryGetValue(typeof(Subscription), out object? value)
        ? value as Subscription
        : null;

    public override async Task OnConnectedAsync()
    {
        RealtimeIdentity? identity = RealtimeIdentity.Resolve(Context.User, Services);
        if (identity is null)
        {
            Context.Abort();
            return;
        }

        RealtimeSessions sessions = Services?.GetService<RealtimeSessions>()
            ?? (presence as PresenceTracker)?.Sessions
            ?? new RealtimeSessions();
        Subscription session = new(identity, sessions, Context);
        Context.Items[typeof(Subscription)] = session;
        try
        {
            await sessions.InOrderAsync(identity.UserGroup, () => SubscribeAsync(session)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (Context.ConnectionAborted.IsCancellationRequested)
        {
            await WithdrawAsync(session).ConfigureAwait(false);
        }
        catch
        {
            await WithdrawAsync(session).ConfigureAwait(false);
            throw;
        }
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        try
        {
            if (Current is { } session)
            {
                await WithdrawAsync(session).ConfigureAwait(false);
            }
        }
        finally
        {
            await base.OnDisconnectedAsync(exception).ConfigureAwait(false);
        }
    }

    public Task JoinChannel(Guid channelId) => WithMembershipAsync(channelId, (identity, token) =>
        Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Channel(identity.TenantId, channelId), token));

    public Task Typing(Guid channelId) => WithMembershipAsync(channelId, async (identity, token) =>
    {
        if (await BeginTypingAsync(identity, channelId, token).ConfigureAwait(false))
        {
            await Clients.OthersInGroup(RealtimeGroups.Channel(identity.TenantId, channelId))
                .SendAsync("ChatTypingStarted", new { channelId, userId = identity.UserId }, token)
                .ConfigureAwait(false);
        }
    });

    private async Task SubscribeAsync(Subscription session)
    {
        CancellationToken token = Context.ConnectionAborted;
        token.ThrowIfCancellationRequested();
        RealtimeIdentity identity = session.Identity;
        if (!session.Sessions.TryAdd(identity.UserGroup, session.Caller))
        {
            Context.Abort();
            return;
        }

        var current = await channels.ListMyChannelIdsAsync(identity.UserId, token).ConfigureAwait(false);
        await Groups.AddToGroupAsync(Context.ConnectionId, identity.UserGroup, token).ConfigureAwait(false);
        await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Tenant(identity.TenantId), token)
            .ConfigureAwait(false);
        foreach (Guid id in current.Distinct())
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Channel(identity.TenantId, id), token)
                .ConfigureAwait(false);
        }

        await base.OnConnectedAsync().ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        bool first = presence.Connect(identity.PresenceKey);
        session.Registered = true;
        if (first)
        {
            await PublishPresenceAsync(identity, true, token).ConfigureAwait(false);
        }

        token.ThrowIfCancellationRequested();
        AppHubLog.Connected(logger, Context.ConnectionId, identity.UserId, current.Count);
    }

    private Task WithdrawAsync(Subscription session) =>
        session.Sessions.InOrderAsync(session.Identity.UserGroup, async () =>
        {
            RealtimeIdentity identity = session.Identity;
            session.Sessions.Remove(identity.UserGroup, session.Caller);
            if (!session.Registered)
            {
                return;
            }

            session.Registered = false;
            if (!presence.Disconnect(identity.PresenceKey))
            {
                return;
            }

            // The socket has already closed. Give its peers a finite, independent delivery window.
            using CancellationTokenSource delivery = new(TimeSpan.FromSeconds(3));
            try
            {
                await PublishPresenceAsync(identity, false, delivery.Token)
                    .WaitAsync(delivery.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (delivery.IsCancellationRequested)
            {
                AppHubLog.DisconnectTimedOut(logger);
            }
        });

    private Task PublishPresenceAsync(RealtimeIdentity identity, bool online, CancellationToken token) =>
        Clients.Group(RealtimeGroups.Tenant(identity.TenantId))
            .SendAsync("PresenceChanged", new { userId = identity.UserId, online }, token);

    private Task WithMembershipAsync(
        Guid channelId,
        Func<RealtimeIdentity, CancellationToken, Task> action)
    {
        if (Current is not { } session ||
            session.Identity != RealtimeIdentity.Resolve(Context.User, Services))
        {
            return Task.CompletedTask;
        }

        return session.Sessions.InOrderAsync(session.Identity.UserGroup, async () =>
        {
            CancellationToken token = Context.ConnectionAborted;
            if (!session.Registered || token.IsCancellationRequested)
            {
                return;
            }

            if (await membership.IsMemberAsync(channelId, session.Identity.UserId, token).ConfigureAwait(false))
            {
                await action(session.Identity, token).ConfigureAwait(false);
            }
        });
    }

    private async Task<bool> BeginTypingAsync(RealtimeIdentity identity, Guid channelId, CancellationToken token)
    {
        string key = "typing:" + RealtimeGroups.Digest($"{channelId:N}:{identity.PresenceKey}");
        if (Services?.GetService<IConnectionMultiplexer>() is { } redis)
        {
            string prefix = Services.GetRequiredService<RealtimeSettings>().KeyPrefix;
            return await redis.GetDatabase()
                .StringSetAsync(prefix + key, 1, TypingCooldown, When.NotExists)
                .WaitAsync(token).ConfigureAwait(false);
        }

        // Calls for this identity are serialized by the host even when the cache has no SET NX.
        if (await cache.GetAsync(key, token).ConfigureAwait(false) is not null)
        {
            return false;
        }

        await cache.SetAsync(key, [1], new() { AbsoluteExpirationRelativeToNow = TypingCooldown }, token)
            .ConfigureAwait(false);
        return true;
    }
}
