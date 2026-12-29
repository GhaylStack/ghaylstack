using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Web.Realtime;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace GhaylStack.Framework.Tests.Realtime;

public sealed class RealtimeHubTests
{
    [Theory]
    [InlineData("viewer", "", true)]
    [InlineData("", "acme", true)]
    [InlineData("00000000-0000-0000-0000-000000000000", "acme", true)]
    [InlineData("viewer", "acme", false)]
    public async Task InvalidIdentityIsAbortedBeforeSubscription(string user, string tenant, bool authenticated)
    {
        using Host host = new();
        using AppHub hub = host.Socket(user, tenant, authenticated);
        await hub.OnConnectedAsync();
        await hub.JoinChannel(Guid.NewGuid());
        await hub.Typing(Guid.NewGuid());
        hub.Context.Received(1).Abort();
        Assert.Empty(host.Groups.ReceivedCalls());
        Assert.Empty(host.MembershipChecks);
        Assert.Empty(host.Events);
    }

    [Fact]
    public async Task PrincipalCannotOverrideAnotherResolvedTenant()
    {
        using Host host = new("globex");
        using AppHub incorrect = host.Socket("person", "acme");
        using AppHub allowed = host.Socket("person", "globex");
        await incorrect.OnConnectedAsync();
        await allowed.OnConnectedAsync();
        incorrect.Context.Received(1).Abort();
        AssertPresence(Assert.Single(host.Events), "tenant:globex", true);
    }

    [Fact]
    public async Task ASlowHandshakeDelaysOnlyTheMatchingSubjectAndTenant()
    {
        using Host host = new();
        using AppHub pending = host.Socket("person", "acme");
        using AppHub tab = host.Socket("person", "acme");
        using AppHub other = host.Socket("person", "globex");
        var lookup = new TaskCompletionSource<IReadOnlyList<Guid>>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.NextLookup = lookup.Task;
        Task first = pending.OnConnectedAsync();
        host.NextLookup = Task.FromResult<IReadOnlyList<Guid>>([]);
        Task same = tab.OnConnectedAsync();
        await other.OnConnectedAsync().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.False(same.IsCompleted);
        AssertPresence(Assert.Single(host.Events), "tenant:globex", true);
        lookup.SetResult([]);
        await Task.WhenAll(first, same);
        await Task.WhenAll(pending.OnDisconnectedAsync(null), tab.OnDisconnectedAsync(null));
        Assert.Collection(host.Events,
            e => AssertPresence(e, "tenant:globex", true),
            e => AssertPresence(e, "tenant:acme", true),
            e => AssertPresence(e, "tenant:acme", false));
    }

    [Fact]
    public async Task TabsShareOnlyTheirOwnTenantsFirstAndLastTransition()
    {
        using Host host = new();
        using CancellationTokenSource closed = new();
        using AppHub first = host.Socket("person", "acme");
        using AppHub second = host.Socket("person", "acme", cancellation: closed.Token);
        using AppHub peer = host.Socket("person", "globex");
        await first.OnConnectedAsync();
        await second.OnConnectedAsync();
        await peer.OnConnectedAsync();
        await first.OnDisconnectedAsync(null);
        await first.OnDisconnectedAsync(null);
        Assert.Equal(2, host.Events.Count);
        await closed.CancelAsync();
        await second.OnDisconnectedAsync(new OperationCanceledException(closed.Token));
        await peer.OnDisconnectedAsync(null);
        Assert.Collection(host.Events,
            e => AssertPresence(e, "tenant:acme", true),
            e => AssertPresence(e, "tenant:globex", true),
            e => AssertPresence(e, "tenant:acme", false),
            e => AssertPresence(e, "tenant:globex", false));
    }

    [Fact]
    public async Task InterruptedHandshakeDoesNotWithdrawAnExistingTab()
    {
        using Host host = new();
        using AppHub existing = host.Socket("person", "acme");
        using AppHub failed = host.Socket("person", "acme");
        using AppHub canceled = host.Socket("person", "acme", cancellation: new CancellationToken(true));
        await existing.OnConnectedAsync();
        host.Groups.AddToGroupAsync(failed.Context.ConnectionId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("Interrupted subscription")));
        await Assert.ThrowsAsync<InvalidOperationException>(failed.OnConnectedAsync);
        await failed.OnDisconnectedAsync(null);
        await canceled.OnConnectedAsync();
        await canceled.OnDisconnectedAsync(null);
        AssertPresence(Assert.Single(host.Events), "tenant:acme", true);
        await existing.OnDisconnectedAsync(null);
        AssertPresence(host.Events.Last(), "tenant:acme", false);
    }

    [Fact]
    public async Task EveryTypingAndJoinChecksMembershipBeforeTheScopedCooldown()
    {
        using Host host = new();
        Guid channel = Guid.NewGuid();
        Guid next = Guid.NewGuid();
        using AppHub sender = host.Socket("person", "acme");
        using AppHub another = host.Socket("person", "globex");
        await sender.OnConnectedAsync();
        await another.OnConnectedAsync();
        await sender.JoinChannel(channel);
        await sender.Typing(channel);
        await host.Groups.DidNotReceive().AddToGroupAsync(
            sender.Context.ConnectionId, RealtimeGroups.Channel("acme", channel), Arg.Any<CancellationToken>());
        Assert.Empty(host.Markers);

        host.AllowMembership = true;
        await sender.JoinChannel(channel);
        await host.Groups.Received(1).AddToGroupAsync(
            sender.Context.ConnectionId, RealtimeGroups.Channel("acme", channel), Arg.Any<CancellationToken>());
        await sender.Typing(channel);
        await sender.Typing(channel);
        await sender.Typing(next);
        await another.Typing(channel);
        Assert.Equal(3, host.Markers.Count);
        Assert.All(host.Markers, marker =>
        {
            Assert.DoesNotContain("person", marker.Key, StringComparison.Ordinal);
            Assert.Equal(TimeSpan.FromSeconds(3), marker.Value.AbsoluteExpirationRelativeToNow);
            Assert.Null(marker.Value.SlidingExpiration);
        });
        host.Markers.Clear();
        await sender.Typing(channel);
        host.AllowMembership = false;
        host.Markers.Clear();
        await sender.Typing(channel);
        Assert.Empty(host.Markers);
        Assert.Collection(host.Events.Where(e => e.Name == "ChatTypingStarted"),
            e => AssertTyping(e, "acme", channel),
            e => AssertTyping(e, "acme", next),
            e => AssertTyping(e, "globex", channel),
            e => AssertTyping(e, "acme", channel));
        Assert.Equal(8, host.MembershipChecks.Count(id => id == channel));
    }

    [Fact]
    public async Task StringRevocationPreservesTheSubjectsOrdinalSpelling()
    {
        using Host host = new();
        using AppHub exact = host.Socket("Agent:3", "acme");
        using AppHub different = host.Socket("agent:3", "acme");
        await exact.OnConnectedAsync();
        await different.OnConnectedAsync();
        Guid channel = Guid.NewGuid();
        var revoker = host.Services.GetRequiredService<IRealtimeMembershipRevoker>();
        await revoker.RemoveAsync("acme", channel, "Agent:3", TestContext.Current.CancellationToken);
        await host.Groups.Received(1).RemoveFromGroupAsync(exact.Context.ConnectionId,
            RealtimeGroups.Channel("acme", channel), Arg.Any<CancellationToken>());
        await host.Groups.DidNotReceive().RemoveFromGroupAsync(
            different.Context.ConnectionId, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RevocationWaitsForAnInFlightHandshakeAndEvictsOnlyTheIntendedAudience()
    {
        using Host host = new();
        Guid user = Guid.NewGuid();
        Guid channel = Guid.NewGuid();
        var lookup = new TaskCompletionSource<IReadOnlyList<Guid>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using AppHub other = host.Socket(user.ToString("D"), "globex");
        using AppHub socket = host.Socket(user.ToString("D"), "acme");
        await other.OnConnectedAsync();
        host.NextLookup = lookup.Task;
        Task connecting = socket.OnConnectedAsync();
        var revoker = host.Services.GetRequiredService<IRealtimeMembershipRevoker>();
        Task removal = revoker.RemoveAsync("acme", channel, user, TestContext.Current.CancellationToken);
        Assert.False(removal.IsCompleted);
        lookup.SetResult([channel, channel]);
        await Task.WhenAll(connecting, removal);
        await host.Groups.Received(1).AddToGroupAsync(socket.Context.ConnectionId,
            RealtimeGroups.User("acme", user), Arg.Any<CancellationToken>());
        await host.Groups.Received(1).AddToGroupAsync(socket.Context.ConnectionId,
            RealtimeGroups.Channel("acme", channel), Arg.Any<CancellationToken>());
        await host.Groups.Received(1).RemoveFromGroupAsync(socket.Context.ConnectionId,
            RealtimeGroups.Channel("acme", channel), Arg.Any<CancellationToken>());
        await host.Groups.DidNotReceive().RemoveFromGroupAsync(
            other.Context.ConnectionId, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    private static void AssertPresence(Delivery delivery, string group, bool online)
    {
        Assert.Equal(group, delivery.Group);
        Assert.Equal("PresenceChanged", delivery.Name);
        Assert.Equal("person", delivery.Payload.GetProperty("userId").GetString());
        Assert.Equal(online, delivery.Payload.GetProperty("online").GetBoolean());
        Assert.False(delivery.Canceled);
    }

    private static void AssertTyping(Delivery delivery, string tenant, Guid channel)
    {
        Assert.Equal("others:" + RealtimeGroups.Channel(tenant, channel), delivery.Group);
        Assert.Equal(channel, delivery.Payload.GetProperty("channelId").GetGuid());
        Assert.Equal("person", delivery.Payload.GetProperty("userId").GetString());
    }

    private sealed record Delivery(string Group, string Name, JsonElement Payload, bool Canceled);

    private sealed class Host : IDisposable, IChannelMembershipChecker, IUserChannelLookup
    {
        private readonly IHubCallerClients _clients = Substitute.For<IHubCallerClients>();
        private readonly IDistributedCache _cache = Substitute.For<IDistributedCache>();

        internal Host(string? resolvedTenant = null)
        {
            var sender = Substitute.For<IHubContext<AppHub>>();
            sender.Groups.Returns(Groups);
            var services = new ServiceCollection();
            if (resolvedTenant is not null)
            {
                var tenant = Substitute.For<ITenantInfo>();
                tenant.Id.Returns(resolvedTenant);
                var scope = Substitute.For<IMultiTenantContext>();
                scope.TenantInfo.Returns(tenant);
                var accessor = Substitute.For<IMultiTenantContextAccessor>();
                accessor.MultiTenantContext.Returns(scope);
                services.AddSingleton(accessor);
            }

            services.AddLogging().AddSingleton(sender).AddGhaylRealtime(new ConfigurationBuilder().Build());
            Services = services.BuildServiceProvider(validateScopes: true);
            _clients.Group(Arg.Any<string>()).Returns(call => Target(call.Arg<string>()));
            _clients.OthersInGroup(Arg.Any<string>()).Returns(call => Target("others:" + call.Arg<string>()));
            _cache.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult<byte[]?>(Markers.ContainsKey(call.Arg<string>()) ? [1] : null));
            _cache.SetAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<DistributedCacheEntryOptions>(),
                Arg.Any<CancellationToken>()).Returns(call =>
                {
                    Markers[call.Arg<string>()] = call.Arg<DistributedCacheEntryOptions>();
                    return Task.CompletedTask;
                });
        }

        internal ServiceProvider Services { get; }
        internal ConcurrentQueue<Delivery> Events { get; } = new();
        internal ConcurrentDictionary<string, DistributedCacheEntryOptions> Markers { get; } = new(StringComparer.Ordinal);
        internal ConcurrentQueue<Guid> MembershipChecks { get; } = new();
        internal Task<IReadOnlyList<Guid>> NextLookup { get; set; } = Task.FromResult<IReadOnlyList<Guid>>([]);

        public ValueTask<bool> IsMemberAsync(Guid channelId, string userId, CancellationToken cancellationToken = default)
        {
            MembershipChecks.Enqueue(channelId);
            return ValueTask.FromResult(AllowMembership);
        }

        public ValueTask<IReadOnlyList<Guid>> ListMyChannelIdsAsync(string userId, CancellationToken cancellationToken = default) =>
            new(NextLookup);
        internal IGroupManager Groups { get; } = Substitute.For<IGroupManager>();
        internal bool AllowMembership { get; set; }

        internal AppHub Socket(string user, string tenant, bool authenticated = true, CancellationToken? cancellation = null)
        {
            var context = Substitute.For<HubCallerContext>();
            ClaimsIdentity identity = new([new Claim("sub", user), new Claim("tid", tenant)],
                authenticated ? "test" : null);
            context.User.Returns(new ClaimsPrincipal(identity));
            context.ConnectionId.Returns(Guid.NewGuid().ToString("N"));
            context.ConnectionAborted.Returns(cancellation ?? TestContext.Current.CancellationToken);
            context.Items.Returns(new Dictionary<object, object?>());
            var request = Substitute.For<IHttpContextFeature>();
            request.HttpContext.Returns(new DefaultHttpContext { RequestServices = Services });
            var features = new FeatureCollection();
            features.Set(request);
            context.Features.Returns(features);
            return new AppHub(this, _cache, this, Services.GetRequiredService<IPresenceTracker>(),
                NullLogger<AppHub>.Instance)
            {
                Clients = _clients,
                Context = context,
                Groups = Groups,
            };
        }

        public void Dispose() => Services.Dispose();

        private IClientProxy Target(string group)
        {
            var target = Substitute.For<IClientProxy>();
            target.SendCoreAsync(Arg.Any<string>(), Arg.Any<object?[]>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    Events.Enqueue(new(group, call.Arg<string>(), JsonSerializer.SerializeToElement(call.Arg<object?[]>()[0]),
                        call.Arg<CancellationToken>().IsCancellationRequested));
                    return Task.CompletedTask;
                });
            return target;
        }
    }
}
