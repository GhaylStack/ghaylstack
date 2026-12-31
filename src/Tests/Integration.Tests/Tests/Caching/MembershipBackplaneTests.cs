using System.IdentityModel.Tokens.Jwt;
using System.Threading.Channels;
using GhaylStack.Framework.Web.Realtime;
using Integration.Tests.Infrastructure;
using Integration.Tests.Infrastructure.Extensions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace Integration.Tests.Tests.Caching;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class MembershipBackplaneTests(GhaylWebApplicationFactory factory)
{
    private const string Tenant = TestConstants.RootTenantId;
    private const string Prefix = "membership-review";
    private static readonly RedisChannel Topic = RedisChannel.Literal(Prefix + ":membership");
    private static readonly TimeSpan DeliveryLimit = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task An_invalidation_crosses_workers_once_and_bad_input_closes_the_current_session()
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        budget.CancelAfter(TimeSpan.FromMinutes(3));
        var ct = budget.Token;
        await using var valkey = new RedisBuilder("valkey/valkey:9.2.1-alpine").Build();
        await valkey.StartAsync(ct);
        var address = valkey.GetConnectionString();
        var login = await new AuthHelper(factory).GetRootAdminTokenAsync(ct);
        var subject = new JwtSecurityTokenHandler().ReadJwtToken(login.AccessToken).Subject;
        await using var host = factory.WithWebHostBuilder(_ => { });
        host.UseKestrel(0);
        using var api = host.CreateClient();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        api.DefaultRequestHeaders.Add("tenant", Tenant);
        var endpoint = new Uri(api.BaseAddress!, "/api/v1/realtime/hub");
        Assert.True(endpoint.IsLoopback);
        var channel = await CreateChannelAsync(api, ct);
        string removed = RealtimeGroups.Channel(Tenant, channel);
        string retained = RealtimeGroups.Channel(Tenant, await CreateChannelAsync(api, ct));

        var live = host.Services.GetRequiredService<IHubContext<AppHub>>();
        var observer = new ObservedGroups(live);
        var presence = Assert.IsType<PresenceTracker>(host.Services.GetRequiredService<IPresenceTracker>());
        await using var receiver = Worker(address, observer, presence);
        await using var sender = Worker(address, live, new PresenceTracker());
        var local = receiver.GetRequiredService<IRealtimeMembershipRevoker>();
        var remote = sender.GetRequiredService<IRealtimeMembershipRevoker>();
        var input = sender.GetRequiredService<IConnectionMultiplexer>().GetSubscriber();
        var lifecycle = Assert.IsAssignableFrom<IHostedService>(local);
        await lifecycle.StartAsync(ct);
        try
        {
            await using var socket = RealtimeTestSocket.Create(endpoint, login.AccessToken, Tenant);
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            socket.Connection.Closed += _ =>
            {
                closed.TrySetResult();
                return Task.CompletedTask;
            };
            var deliveries = Channel.CreateUnbounded<string>();
            using var watch = socket.Connection.On<string>("delivery", value =>
            {
                deliveries.Writer.TryWrite(value);
            });
            await socket.StartAndWaitForServerAsync();
            await live.Clients.Group(removed).SendAsync("delivery", "initial", ct);
            Assert.Equal("initial", await NextAsync(deliveries.Reader, ct));

            // The subscription queue consumes these on one connection in publish order.
            // A wrong tenant and an empty envelope must have no visible effect.
            await remote.RemoveAsync("neighbour", channel, subject, ct);
            Assert.Equal(1L, await input.PublishAsync(Topic, "null").WaitAsync(ct));
            await remote.RemoveAsync(Tenant, channel, subject, ct);
            Assert.Equal(removed, await NextAsync(observer.Completed, ct));

            // The live group manager has completed the previous removal.
            // A retained group on that same socket supplies a positive delivery barrier.
            await live.Clients.Group(removed).SendAsync("delivery", "unexpected", ct);
            await live.Clients.Group(retained).SendAsync("delivery", "retained", ct);
            Assert.Equal("retained", await NextAsync(deliveries.Reader, ct));

            // Replaying a withdrawal is harmless. Its own publication must not be re-applied.
            await local.RemoveAsync(Tenant, channel, subject, ct);
            Assert.Equal(removed, await NextAsync(observer.Completed, ct));
            var boundary = Guid.NewGuid();
            await remote.RemoveAsync(Tenant, boundary, subject, ct);
            Assert.Equal(RealtimeGroups.Channel(Tenant, boundary), await NextAsync(observer.Completed, ct));

            Assert.Equal(1L, await input.PublishAsync(Topic, "{").WaitAsync(ct));
            await closed.Task.WaitAsync(DeliveryLimit, ct);
            await using var fresh = RealtimeTestSocket.Create(endpoint, login.AccessToken, Tenant);
            await fresh.StartAndWaitForServerAsync();
            Assert.Equal(HubConnectionState.Connected, fresh.Connection.State);
        }
        finally
        {
            var cleanup = TestContext.Current.CancellationToken;
            await lifecycle.StopAsync(cleanup).WaitAsync(DeliveryLimit, cleanup);
        }

        Assert.Equal(0L, await input.PublishAsync(Topic, "null").WaitAsync(ct));
    }

    private static async Task<Guid> CreateChannelAsync(HttpClient client, CancellationToken token)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/chat/channels", new
        {
            name = $"review-{Guid.NewGuid():N}",
            isPrivate = false,
            description = (string?)null
        }, token);
        response.EnsureSuccessStatusCode();
        return await response.DeserializeAsync<Guid>(token);
    }

    private static ServiceProvider Worker(string address, IHubContext<AppHub> hub, IPresenceTracker presence)
    {
        using var config = new ConfigurationManager();
        config["CachingOptions:Redis"] = address;
        config["RealtimeOptions:UnprefixedChannel"] = Prefix;
        return new ServiceCollection()
            .AddLogging()
            .AddSingleton(hub)
            .AddSingleton(presence)
            .AddGhaylRealtime(config)
            .BuildServiceProvider(validateScopes: true);
    }

    private static async Task<string> NextAsync(ChannelReader<string> source, CancellationToken ct) =>
        await source.ReadAsync(ct).AsTask().WaitAsync(DeliveryLimit, ct);

    // Observe completed removals without replacing the real SignalR delivery path.
    private sealed class ObservedGroups(IHubContext<AppHub> hub) : IHubContext<AppHub>, IGroupManager
    {
        private readonly Channel<string> _events = Channel.CreateUnbounded<string>();
        internal ChannelReader<string> Completed => _events.Reader;
        public IHubClients Clients => hub.Clients;
        public IGroupManager Groups => this;

        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) =>
            hub.Groups.AddToGroupAsync(connectionId, groupName, cancellationToken);

        public async Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            await hub.Groups.RemoveFromGroupAsync(connectionId, groupName, cancellationToken);
            _events.Writer.TryWrite(groupName);
        }
    }
}
