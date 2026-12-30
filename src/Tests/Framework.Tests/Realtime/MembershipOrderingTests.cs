using System.Security.Claims;
using GhaylStack.Framework.Web.Realtime;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace GhaylStack.Framework.Tests.Realtime;

public sealed class MembershipOrderingTests : IDisposable
{
    private readonly IGroupManager _groups = Substitute.For<IGroupManager>();
    private readonly ServiceProvider _host;
    private readonly IRealtimeMembershipRevoker _worker;
    private readonly Guid _one = Guid.NewGuid();
    private readonly Guid _two = Guid.NewGuid();

    public MembershipOrderingTests()
    {
        var hub = Substitute.For<IHubContext<AppHub>>();
        hub.Groups.Returns(_groups);
        using var config = new ConfigurationManager();
        _host = new ServiceCollection().AddLogging().AddSingleton(hub)
            .AddGhaylRealtime(config).BuildServiceProvider(validateScopes: true);
        _worker = _host.GetRequiredService<IRealtimeMembershipRevoker>();
    }

    [Fact]
    public async Task Withdrawal_and_a_second_revocation_take_their_turn_only_for_the_bound_audience()
    {
        using var leaving = Tab("north");
        using var active = Tab("north");
        using var other = Tab("south");
        await Task.WhenAll(leaving.OnConnectedAsync(), active.OnConnectedAsync(), other.OnConnectedAsync());
        var token = TestContext.Current.CancellationToken;
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string first = RealtimeGroups.Channel("north", _one);
        string later = RealtimeGroups.Channel("north", _two);
        string independent = RealtimeGroups.Channel("south", _two);
        _groups.RemoveFromGroupAsync(leaving.Context.ConnectionId, first, token).Returns(hold.Task);

        var removal = _worker.RemoveAsync("north", _one, "editor", token);
        var withdrawal = leaving.OnDisconnectedAsync(null);
        var followUp = _worker.RemoveAsync("north", _two, "editor", token);
        try
        {
            await _worker.RemoveAsync("south", _two, "editor", token).WaitAsync(TimeSpan.FromSeconds(10), token);
            await _groups.Received(1).RemoveFromGroupAsync(other.Context.ConnectionId, independent, token);
            await _groups.Received(1).RemoveFromGroupAsync(active.Context.ConnectionId, first, token);
            Assert.False(removal.IsCompleted);
            Assert.False(withdrawal.IsCompleted);
            Assert.False(followUp.IsCompleted);
            await _groups.DidNotReceive().RemoveFromGroupAsync(Arg.Any<string>(), later, token);
        }
        finally
        {
            hold.TrySetResult();
            await Task.WhenAll(removal, withdrawal, followUp).WaitAsync(TimeSpan.FromSeconds(10), token);
        }

        await _groups.Received(1).RemoveFromGroupAsync(leaving.Context.ConnectionId, first, token);
        await _groups.Received(1).RemoveFromGroupAsync(active.Context.ConnectionId, later, token);
        await _groups.DidNotReceive().RemoveFromGroupAsync(leaving.Context.ConnectionId, later, token);
        await _groups.DidNotReceive().RemoveFromGroupAsync(other.Context.ConnectionId, later, token);
        await Task.WhenAll(active.OnDisconnectedAsync(null), other.OnDisconnectedAsync(null));
    }

    [Fact]
    public async Task Stopping_before_a_subscription_exists_is_safe_and_does_not_cancel_local_eviction()
    {
        var token = TestContext.Current.CancellationToken;
        using var tab = Tab("north");
        await tab.OnConnectedAsync();
        var lifecycle = Assert.IsAssignableFrom<IHostedService>(_worker);
        await lifecycle.StopAsync(token);
        await _worker.RemoveAsync("north", _one, "editor", token);
        await _groups.Received(1).RemoveFromGroupAsync(
            tab.Context.ConnectionId, RealtimeGroups.Channel("north", _one), token);
        await tab.OnDisconnectedAsync(null);
    }

    private AppHub Tab(string tenant)
    {
        var context = Substitute.For<HubCallerContext>();
        var principal = new ClaimsIdentity([new Claim("tenant", tenant), new Claim("sub", "editor")], "fixture");
        context.User.Returns(new ClaimsPrincipal(principal));
        context.Features.Returns(new FeatureCollection());
        context.Items.Returns(new Dictionary<object, object?>());
        context.ConnectionId.Returns(Guid.NewGuid().ToString("N"));
        context.ConnectionAborted.Returns(TestContext.Current.CancellationToken);
        var lookup = Substitute.For<IUserChannelLookup>();
        lookup.ListMyChannelIdsAsync("editor", Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<Guid>)[_one, _two]);
        return new AppHub(Substitute.For<IChannelMembershipChecker>(), Substitute.For<IDistributedCache>(),
            lookup, _host.GetRequiredService<IPresenceTracker>(), NullLogger<AppHub>.Instance)
        {
            Context = context,
            Groups = _groups,
            Clients = Substitute.For<IHubCallerClients>()
        };
    }

    public void Dispose() => _host.Dispose();
}
