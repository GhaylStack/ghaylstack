using System.IdentityModel.Tokens.Jwt;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Channels;
using GhaylStack.Framework.Web.Realtime;
using Integration.Tests.Infrastructure;
using Integration.Tests.Infrastructure.Extensions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using StackExchange.Redis;
using StackExchange.Redis.Configuration;
using Testcontainers.Redis;

namespace Integration.Tests.Tests.Caching;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class MembershipRecoveryTests(GhaylWebApplicationFactory factory)
{
    private const string Tenant = TestConstants.RootTenantId;
    private const string Prefix = "membership-recovery";
    private const string Channels = "/api/v1/chat/channels";
    private static readonly RedisChannel Topic = RedisChannel.Literal(Prefix + ":membership");
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(25);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Subscriber_loss_blocks_admission_and_recovery_rechecks_membership(bool restoreCommandsFirst)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        budget.CancelAfter(TimeSpan.FromMinutes(4));
        var ct = budget.Token;
        await using var valkey = new RedisBuilder("valkey/valkey:9.2.1-alpine")
            .WithCreateParameterModifier(parameters =>
            {
                var host = parameters.HostConfig ?? throw new InvalidOperationException("Missing container settings.");
                var port = host.PortBindings?.Single().Value.Single()
                    ?? throw new InvalidOperationException("Expected one Valkey port.");
                host.PublishAllPorts = false;
                port.HostIP = IPAddress.Loopback.ToString();
            })
            .Build();
        await valkey.StartAsync(ct);
        Assert.True(valkey.Hostname is "localhost" or "127.0.0.1");
        var loopback = new IPEndPoint(IPAddress.Loopback, valkey.GetMappedPublicPort(6379));
        var address = loopback.ToString();
        var transport = new ReceiverTransport();
        await using var publisher = await ConnectionMultiplexer.ConnectAsync(address).WaitAsync(Limit, ct);
        var options = ConfigurationOptions.Parse(address);
        options.Protocol = RedisProtocol.Resp2;
        options.Tunnel = transport;
        options.ReconnectRetryPolicy = new LinearRetry(300);
        await using var subscriber = await ConnectionMultiplexer.ConnectAsync(options).WaitAsync(Limit, ct);

        var login = await new AuthHelper(factory).GetRootAdminTokenAsync(ct);
        string token = login.AccessToken;
        string subject = new JwtSecurityTokenHandler().ReadJwtToken(token).Subject;
        await using var sender = Host(publisher, address);
        using var write = Client(sender, token);
        await using var receiver = Host(subscriber, address);
        using var read = Client(receiver, token);
        Assert.NotEqual(write.BaseAddress!.Port, read.BaseAddress!.Port);
        var hub = receiver.Services.GetRequiredService<IHubContext<AppHub>>();
        var worker = receiver.Services.GetRequiredService<Worker>();
        var url = new Uri(read.BaseAddress!, "/api/v1/realtime/hub");
        var input = publisher.GetSubscriber();
        var output = subscriber.GetSubscriber();
        var server = publisher.GetServer(loopback);
        Assert.True(output.IsConnected(Topic));
        await ExpectSubscribersAsync(server, 2, ct);

        var removed = await CreateAsync(write, ct);
        var retained = await CreateAsync(write, ct);
        var later = await CreateAsync(write, ct);
        await ExpectReadAsync(read, removed, HttpStatusCode.OK, ct);
        await using var first = RealtimeTestSocket.Create(url, token, Tenant);
        await using var second = RealtimeTestSocket.Create(url, token, Tenant);
        var firstClosed = Closed(first);
        var secondClosed = Closed(second);
        var before = Channel.CreateUnbounded<string>();
        using var initial = Listen(first, before.Writer);
        await first.StartAndWaitForServerAsync().WaitAsync(ct);
        await second.StartAndWaitForServerAsync().WaitAsync(ct);
        await SendAsync(hub, removed, "initial", ct);
        Assert.Equal("initial", await NextAsync(before.Reader, ct));
        Assert.False(firstClosed.IsCompleted);
        Assert.False(secondClosed.IsCompleted);

        try
        {
            await ChangeAsync(subscriber, ConnectionType.Subscription, transport.Subscription, restore: false, ct);
            await Task.WhenAll(firstClosed, secondClosed).WaitAsync(Limit, ct);
            await ExpectSubscribersAsync(server, 1, ct);
            await subscriber.GetDatabase().PingAsync().WaitAsync(Limit, ct);
            Assert.False(output.IsConnected(Topic));
            await ExpectRefusedAsync(url, token, ct);

            if (restoreCommandsFirst)
            {
                // A genuine command connection restoration must leave the admission gate closed.
                await ChangeAsync(subscriber, ConnectionType.Interactive, transport.Commands, restore: false, ct);
                await ChangeAsync(subscriber, ConnectionType.Interactive, transport.Commands, restore: true, ct);
                await subscriber.GetDatabase().PingAsync().WaitAsync(Limit, ct);
                Assert.False(output.IsConnected(Topic));
                await ExpectSubscribersAsync(server, 1, ct);
                await ExpectRefusedAsync(url, token, ct);
            }

            // A second queue on the sender's existing subscription witnesses the actual API publication.
            await LeaveWhileOfflineAsync(write, input, removed, subject, ct);
            await ExpectReadAsync(read, removed, HttpStatusCode.NotFound, ct);
            await ExpectReadAsync(read, retained, HttpStatusCode.OK, ct);
            await ExpectSubscribersAsync(server, 1, ct);
            await ChangeAsync(subscriber, ConnectionType.Subscription, transport.Subscription, restore: true, ct);
            await ExpectSubscribersAsync(server, 2, ct);
            Assert.True(output.IsConnected(Topic));
        }
        finally
        {
            transport.Commands.Resume();
            transport.Subscription.Resume();
        }

        await using var fresh = RealtimeTestSocket.Create(url, token, Tenant);
        var after = Channel.CreateUnbounded<string>();
        using var restored = Listen(fresh, after.Writer);
        await fresh.StartAndWaitForServerAsync().WaitAsync(ct);
        await ExpectExcludedAsync(hub, after.Reader, removed, retained, "automatic", ct);
        await fresh.Connection.InvokeAsync("JoinChannel", removed, ct).WaitAsync(Limit, ct);
        await ExpectExcludedAsync(hub, after.Reader, removed, retained, "explicit", ct);

        // A new durable change must reach the restored queue and remove the live group.
        await SendAsync(hub, later, "joined", ct);
        Assert.Equal("joined", await NextAsync(after.Reader, ct));
        await LeaveAsync(write, later, subject, ct);
        Assert.Equal(RealtimeGroups.Channel(Tenant, later), await NextAsync(worker.Removals, ct));
        await ExpectExcludedAsync(hub, after.Reader, later, retained, "live", ct);
        Assert.Equal(HubConnectionState.Connected, fresh.Connection.State);
    }

    private WebApplicationFactory<Program> Host(IConnectionMultiplexer connection, string address)
    {
        // Keep the fixture's normal cache, auth, PostgreSQL and local SignalR delivery on each host.
        var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(provider => new Worker(provider.GetRequiredService<IHubContext<AppHub>>(),
                provider.GetRequiredService<IPresenceTracker>(), connection, address));
            services.AddSingleton<IRealtimeMembershipRevoker>(provider => provider.GetRequiredService<Worker>().Revoker);
            services.AddSingleton<IHostedService>(provider => (IHostedService)provider.GetRequiredService<Worker>().Revoker);
        }));
        // The derived factory delegates host creation. Bind each actual server independently.
        host.UseKestrel(static options => options.Listen(IPAddress.Loopback, 0));
        return host;
    }

    private static HttpClient Client(WebApplicationFactory<Program> host, string token)
    {
        var client = host.CreateClient();
        Assert.True(client.BaseAddress!.IsLoopback);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client.DefaultRequestHeaders.Add("tenant", Tenant);
        return client;
    }

    private static async Task<Guid> CreateAsync(HttpClient client, CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync(Channels, new
        {
            name = $"recovery-{Guid.NewGuid():N}",
            isPrivate = true,
            description = (string?)null
        }, ct);
        return await response.DeserializeAsync<Guid>(ct);
    }

    private static async Task ExpectReadAsync(HttpClient client, Guid id, HttpStatusCode expected, CancellationToken ct)
    {
        using var response = await client.GetAsync($"{Channels}/{id}", ct);
        Assert.Equal(expected, response.StatusCode);
    }

    private static async Task LeaveAsync(HttpClient client, Guid id, string subject, CancellationToken ct)
    {
        using var response = await client.DeleteAsync($"{Channels}/{id}/members/{subject}", ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task LeaveWhileOfflineAsync(
        HttpClient client, ISubscriber sender, Guid id, string subject, CancellationToken ct)
    {
        var witness = await sender.SubscribeAsync(Topic).WaitAsync(Limit, ct);
        try
        {
            await LeaveAsync(client, id, subject, ct);
            var message = await witness.ReadAsync(ct).AsTask().WaitAsync(Limit, ct);
            using var envelope = JsonDocument.Parse(message.Message.ToString());
            var root = envelope.RootElement;
            Assert.NotEqual(Guid.Empty, root.GetProperty("Origin").GetGuid());
            Assert.Equal(Tenant, root.GetProperty("TenantId").GetString());
            Assert.Equal(id, root.GetProperty("ChannelId").GetGuid());
            Assert.Equal(subject, root.GetProperty("UserId").GetString());
        }
        finally
        {
            await witness.UnsubscribeAsync().WaitAsync(Limit, ct);
        }
    }

    private static async Task ExpectSubscribersAsync(IServer server, long expected, CancellationToken ct)
    {
        // Reconnect events can precede server-side processing of SUBSCRIBE.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(Limit);
        using var poll = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
        while (await server.SubscriptionSubscriberCountAsync(Topic).WaitAsync(deadline.Token) != expected)
        {
            await poll.WaitForNextTickAsync(deadline.Token);
        }
    }

    private static Task Closed(RealtimeTestSocket socket)
    {
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        socket.Connection.Closed += _ =>
        {
            signal.TrySetResult();
            return Task.CompletedTask;
        };
        return signal.Task;
    }

    private static async Task ExpectRefusedAsync(Uri endpoint, string token, CancellationToken ct)
    {
        await using var attempt = RealtimeTestSocket.Create(endpoint, token, Tenant);
        var closed = Closed(attempt);
        // The SignalR transport handshake precedes AppHub admission. Only a server close counts.
        await attempt.StartAsync().WaitAsync(ct);
        await closed.WaitAsync(Limit, ct);
        Assert.Equal(HubConnectionState.Disconnected, attempt.Connection.State);
    }

    private static IDisposable Listen(RealtimeTestSocket socket, ChannelWriter<string> writer) =>
        socket.Connection.On<string>("probe", value => { writer.TryWrite(value); });

    private static async Task<string> NextAsync(ChannelReader<string> reader, CancellationToken ct) =>
        await reader.ReadAsync(ct).AsTask().WaitAsync(Limit, ct);

    private static Task SendAsync(IHubContext<AppHub> hub, Guid id, string marker, CancellationToken ct) =>
        hub.Clients.Group(RealtimeGroups.Channel(Tenant, id)).SendAsync("probe", marker, ct);

    private static async Task ExpectExcludedAsync(
        IHubContext<AppHub> hub, ChannelReader<string> inbox, Guid excluded, Guid allowed, string marker, CancellationToken ct)
    {
        await SendAsync(hub, excluded, "unexpected", ct);
        await SendAsync(hub, allowed, marker, ct);
        Assert.Equal(marker, await NextAsync(inbox, ct));
    }

    private static async Task ChangeAsync(
        IConnectionMultiplexer connection, ConnectionType type, Link link, bool restore, CancellationToken ct)
    {
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Observe(object? sender, ConnectionFailedEventArgs change)
        {
            if (change.ConnectionType == type)
            {
                signal.TrySetResult();
            }
        }

        try
        {
            if (restore)
            {
                connection.ConnectionRestored += Observe;
                link.Resume();
            }
            else
            {
                connection.ConnectionFailed += Observe;
                link.Suspend();
            }
            await signal.Task.WaitAsync(Limit, ct);
        }
        finally
        {
            connection.ConnectionFailed -= Observe;
            connection.ConnectionRestored -= Observe;
        }
    }

    // The client owns the physical sockets. Hold only that client's future connects before TCP.
    private sealed class ReceiverTransport : Tunnel
    {
        internal Link Commands { get; } = new();
        internal Link Subscription { get; } = new();

        public override ValueTask BeforeSocketConnectAsync(
            EndPoint endPoint, ConnectionType connectionType, Socket? socket, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(socket);
            var link = connectionType switch
            {
                ConnectionType.Subscription => Subscription,
                ConnectionType.Interactive => Commands,
                _ => throw new InvalidOperationException("Unexpected receiver connection type.")
            };
            return link.CaptureAsync(socket, cancellationToken);
        }
    }

    private sealed class Link
    {
        private readonly Lock _sync = new();
        private Socket? _socket;
        private TaskCompletionSource? _resume;

        internal ValueTask CaptureAsync(Socket socket, CancellationToken ct)
        {
            lock (_sync)
            {
                _socket = socket;
                return _resume is null ? ValueTask.CompletedTask : new ValueTask(_resume.Task.WaitAsync(Limit, ct));
            }
        }

        internal void Suspend()
        {
            Socket socket;
            lock (_sync)
            {
                socket = _socket ?? throw new InvalidOperationException("No receiver socket to suspend.");
                _resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            socket.Shutdown(SocketShutdown.Both);
        }

        internal void Resume()
        {
            lock (_sync)
            {
                _resume?.TrySetResult();
                _resume = null;
            }
        }
    }

    // Share each host's real session registry through its PresenceTracker. Observe actual group completion.
    private sealed class Worker : IAsyncDisposable, IHubContext<AppHub>, IGroupManager
    {
        private readonly IHubContext<AppHub> _hub;
        private readonly ServiceProvider _services;
        private readonly Channel<string> _completed = Channel.CreateUnbounded<string>();

        internal Worker(IHubContext<AppHub> hub, IPresenceTracker presence, IConnectionMultiplexer connection, string address)
        {
            _hub = hub;
            using var config = new ConfigurationManager();
            config["CachingOptions:Redis"] = address;
            config["RealtimeOptions:UnprefixedChannel"] = Prefix;
            _services = new ServiceCollection().AddLogging()
                .AddSingleton<IHubContext<AppHub>>(this)
                .AddSingleton<IPresenceTracker>(Assert.IsType<PresenceTracker>(presence))
                .AddSingleton(connection)
                .AddGhaylRealtime(config)
                .BuildServiceProvider(validateScopes: true);
            Revoker = _services.GetRequiredService<IRealtimeMembershipRevoker>();
        }

        internal IRealtimeMembershipRevoker Revoker { get; }
        internal ChannelReader<string> Removals => _completed.Reader;
        public IHubClients Clients => _hub.Clients;
        public IGroupManager Groups => this;

        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) =>
            _hub.Groups.AddToGroupAsync(connectionId, groupName, cancellationToken);

        public async Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            await _hub.Groups.RemoveFromGroupAsync(connectionId, groupName, cancellationToken);
            _completed.Writer.TryWrite(groupName);
        }

        public ValueTask DisposeAsync() => _services.DisposeAsync();
    }
}
