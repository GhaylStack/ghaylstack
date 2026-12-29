using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace GhaylStack.Framework.Web.Realtime;

/// <summary>Apply locally before returning. Other workers receive an idempotent invalidation over pub/sub.</summary>
internal sealed class MembershipRevoker(
    RealtimeSessions sessions,
    RealtimeSettings settings,
    IHubContext<AppHub> hub,
    ILogger<MembershipRevoker> logger,
    IConnectionMultiplexer? redis = null) : IRealtimeMembershipRevoker, IHostedService
{
    private sealed record Removal(Guid Origin, string TenantId, Guid ChannelId, string UserId);

    private readonly Guid _worker = Guid.NewGuid();
    private readonly RedisChannel _channel = RedisChannel.Literal(settings.BackplanePrefix + ":membership");
    private ChannelMessageQueue? _subscription;

    public Task RemoveAsync(
        string tenantId,
        Guid channelId,
        Guid userId,
        CancellationToken cancellationToken = default) =>
        RemoveAsync(tenantId, channelId, userId.ToString("D"), cancellationToken);

    public async Task RemoveAsync(
        string tenantId,
        Guid channelId,
        string userId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var removal = new Removal(_worker, tenantId, channelId, userId);
        Task local = RemoveLocalAsync(removal, cancellationToken);
        if (settings.BackplanePrefix is null)
        {
            await local.ConfigureAwait(false);
            return;
        }

        var delivery = Subscriber().PublishAsync(_channel, JsonSerializer.Serialize(removal));
        await Task.WhenAll(local, delivery).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _subscription = await Subscriber().SubscribeAsync(_channel).WaitAsync(cancellationToken).ConfigureAwait(false);
        _subscription.OnMessage(ReceiveAsync);
        redis!.ConnectionFailed += OnConnectionFailure;
        redis.ConnectionRestored += OnConnectionRestored;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_subscription is not null)
        {
            redis!.ConnectionFailed -= OnConnectionFailure;
            redis.ConnectionRestored -= OnConnectionRestored;
            await _subscription.UnsubscribeAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private ISubscriber Subscriber() => redis?.GetSubscriber()
        ?? throw new InvalidOperationException("Realtime membership invalidation requires a Redis connection.");

    private void OnConnectionFailure(object? sender, ConnectionFailedEventArgs args)
    {
        // Pub/sub has no replay. A fresh handshake rebuilds subscriptions from current membership.
        sessions.AbortAll(suspendAdmissions: true);
    }

    private void OnConnectionRestored(object? sender, ConnectionFailedEventArgs args)
    {
        if (Subscriber().IsConnected(_channel))
        {
            sessions.ResumeAdmissions();
        }
    }

    private async Task ReceiveAsync(ChannelMessage message)
    {
        try
        {
            var change = JsonSerializer.Deserialize<Removal>(message.Message.ToString());
            if (change is not null && change.Origin != _worker &&
                !string.IsNullOrWhiteSpace(change.TenantId) && !string.IsNullOrWhiteSpace(change.UserId))
            {
                await RemoveLocalAsync(change, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (JsonException)
        {
            sessions.AbortAll();
            AppHubLog.RemovalFailed(logger);
        }
    }

    private Task RemoveLocalAsync(Removal change, CancellationToken token)
    {
        string audience = RealtimeGroups.User(change.TenantId, change.UserId);
        string channel = RealtimeGroups.Channel(change.TenantId, change.ChannelId);
        return sessions.InOrderAsync(audience, () => Task.WhenAll(
            sessions.Snapshot(audience).Select(socket => RemoveOneAsync(socket, channel, token))));
    }

    private async Task RemoveOneAsync(HubCallerContext socket, string group, CancellationToken token)
    {
        try
        {
            await hub.Groups.RemoveFromGroupAsync(socket.ConnectionId, group, token).ConfigureAwait(false);
        }
        catch
        {
            socket.Abort();
            AppHubLog.RemovalFailed(logger);
            throw;
        }
    }
}
