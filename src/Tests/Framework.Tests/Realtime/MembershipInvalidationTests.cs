using System.Security.Claims;
using System.Text.Json;
using GhaylStack.Framework.Web.Realtime;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;

namespace GhaylStack.Framework.Tests.Realtime;

public sealed class MembershipInvalidationTests : IDisposable
{
    private readonly Guid _channel = Guid.NewGuid();
    private readonly IGroupManager _groups = Substitute.For<IGroupManager>();
    private readonly ISubscriber _subscriber = Substitute.For<ISubscriber>();
    private readonly ServiceProvider _host;
    private readonly IRealtimeMembershipRevoker _revoker;
    private readonly PresenceTracker _presence;

    public MembershipInvalidationTests()
    {
        var redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetSubscriber().Returns(_subscriber);
        var hub = Substitute.For<IHubContext<AppHub>>();
        hub.Groups.Returns(_groups);
        using var config = new ConfigurationManager();
        config["CachingOptions:Redis"] = "cache.invalid:6379";
        config["CachingOptions:KeyPrefix"] = "test";
        _host = new ServiceCollection().AddLogging().AddSingleton(redis).AddSingleton(hub)
            .AddGhaylRealtime(config).BuildServiceProvider(validateScopes: true);
        _revoker = _host.GetRequiredService<IRealtimeMembershipRevoker>();
        _presence = Assert.IsType<PresenceTracker>(_host.GetRequiredService<IPresenceTracker>());
    }

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task PublicationUsesTheConfiguredNamespaceAndRemovalWaitsForBothOutcomes()
    {
        using var tab = Socket("acme");
        await tab.OnConnectedAsync();
        var local = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var remote = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        string group = RealtimeGroups.Channel("acme", _channel);
        var ct = TestContext.Current.CancellationToken;
        _groups.RemoveFromGroupAsync(tab.Context.ConnectionId, group, ct).Returns(local.Task);
        string? payload = null;
        _subscriber.PublishAsync(RedisChannel.Literal("test:signalr:membership"), Arg.Any<RedisValue>())
            .Returns(call =>
            {
                payload = call.Arg<RedisValue>().ToString();
                return remote.Task;
            });

        Task removal = _revoker.RemoveAsync("acme", _channel, "writer", ct);
        Assert.NotNull(payload);
        using var message = JsonDocument.Parse(payload);
        Assert.Equal("acme", message.RootElement.GetProperty("TenantId").GetString());
        Assert.Equal("writer", message.RootElement.GetProperty("UserId").GetString());
        Assert.Equal(_channel, message.RootElement.GetProperty("ChannelId").GetGuid());
        Assert.NotEqual(Guid.Empty, message.RootElement.GetProperty("Origin").GetGuid());
        Assert.False(removal.IsCompleted);
        remote.SetResult(1);
        Assert.False(removal.IsCompleted);
        local.SetResult();
        await removal.WaitAsync(TimeSpan.FromSeconds(5), ct);
        await _groups.Received(1).RemoveFromGroupAsync(tab.Context.ConnectionId, group, ct);
        tab.Context.DidNotReceive().Abort();
    }

    [Fact]
    public async Task AFaultyTabIsAbortedWithoutSuppressingPeerRemovalOrInvalidation()
    {
        using var broken = Socket("acme");
        using var sibling = Socket("acme");
        using var unrelated = Socket("globex");
        await Task.WhenAll(broken.OnConnectedAsync(), sibling.OnConnectedAsync(), unrelated.OnConnectedAsync());
        var ct = TestContext.Current.CancellationToken;
        string group = RealtimeGroups.Channel("acme", _channel);
        var failure = new InvalidOperationException("Synthetic group failure.");
        _groups.RemoveFromGroupAsync(broken.Context.ConnectionId, group, ct).Returns(Task.FromException(failure));

        var observed = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _revoker.RemoveAsync("acme", _channel, "writer", ct));

        Assert.Same(failure, observed);
        broken.Context.Received(1).Abort();
        sibling.Context.DidNotReceive().Abort();
        unrelated.Context.DidNotReceive().Abort();
        await _groups.Received(1).RemoveFromGroupAsync(sibling.Context.ConnectionId, group, ct);
        await _groups.DidNotReceive().RemoveFromGroupAsync(
            unrelated.Context.ConnectionId, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _subscriber.Received(1).PublishAsync(RedisChannel.Literal("test:signalr:membership"), Arg.Any<RedisValue>());

        await broken.OnDisconnectedAsync(failure);
        await _revoker.RemoveAsync("acme", _channel, "writer", ct);
        await _groups.Received(2).RemoveFromGroupAsync(sibling.Context.ConnectionId, group, ct);
    }

    [Fact]
    public async Task ABackplaneFailureDoesNotUndoLocalEvictionOrReportSuccess()
    {
        using var tab = Socket("acme");
        await tab.OnConnectedAsync();
        var fault = new TimeoutException("Synthetic backplane timeout.");
        _subscriber.PublishAsync(Arg.Any<RedisChannel>(), Arg.Any<RedisValue>()).Returns(Task.FromException<long>(fault));
        var ct = TestContext.Current.CancellationToken;

        var observed = await Assert.ThrowsAsync<TimeoutException>(
            () => _revoker.RemoveAsync("acme", _channel, "writer", ct));

        Assert.Same(fault, observed);
        await _groups.Received(1).RemoveFromGroupAsync(
            tab.Context.ConnectionId, RealtimeGroups.Channel("acme", _channel), ct);
    }

    [Fact]
    public async Task SuspendingAdmissionsClosesAllTenantsAndRequiresAFreshHandshake()
    {
        using var first = Socket("acme");
        using var second = Socket("globex");
        await Task.WhenAll(first.OnConnectedAsync(), second.OnConnectedAsync());
        _presence.Sessions.AbortAll(suspendAdmissions: true);
        first.Context.Received(1).Abort();
        second.Context.Received(1).Abort();
        await Task.WhenAll(first.OnDisconnectedAsync(null), second.OnDisconnectedAsync(null));

        using var waiting = Socket("acme");
        await waiting.OnConnectedAsync();
        waiting.Context.Received(1).Abort();
        _presence.Sessions.ResumeAdmissions();
        await waiting.JoinChannel(_channel);
        await _groups.DidNotReceive().AddToGroupAsync(
            waiting.Context.ConnectionId, Arg.Any<string>(), Arg.Any<CancellationToken>());

        using var fresh = Socket("acme");
        await fresh.OnConnectedAsync();
        fresh.Context.DidNotReceive().Abort();
        await _groups.Received(1).AddToGroupAsync(fresh.Context.ConnectionId,
            RealtimeGroups.Channel("acme", _channel), Arg.Any<CancellationToken>());
    }

    private AppHub Socket(string tenant)
    {
        var context = Substitute.For<HubCallerContext>();
        var unverified = new ClaimsIdentity([new Claim("tenant", "unverified")]);
        var selected = new ClaimsIdentity([new Claim("tenant", tenant), new Claim("sub", "writer")], "test");
        context.User.Returns(new ClaimsPrincipal([unverified, selected]));
        context.Features.Returns(new FeatureCollection());
        context.ConnectionId.Returns(Guid.NewGuid().ToString("N"));
        context.Items.Returns(new Dictionary<object, object?>());
        context.ConnectionAborted.Returns(TestContext.Current.CancellationToken);
        var lookup = Substitute.For<IUserChannelLookup>();
        lookup.ListMyChannelIdsAsync("writer", Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<Guid>)[_channel]);
        var membership = Substitute.For<IChannelMembershipChecker>();
        membership.IsMemberAsync(_channel, "writer", Arg.Any<CancellationToken>()).Returns(true);
        return new AppHub(membership, Substitute.For<IDistributedCache>(), lookup, _presence, NullLogger<AppHub>.Instance)
        {
            Context = context,
            Groups = _groups,
            Clients = Substitute.For<IHubCallerClients>(),
        };
    }
}
