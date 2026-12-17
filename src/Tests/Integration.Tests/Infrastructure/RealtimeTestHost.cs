using System.Net.Http.Headers;
using Integration.Tests.Infrastructure.Extensions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;

namespace Integration.Tests.Infrastructure;

/// <summary>
/// A real loopback listener per scenario. Keep the HTTP publisher, hub connections
/// and presence reads on the same host because SignalR groups are process-local.
/// The factory still supplies the suite's isolated databases and authentication.
/// </summary>
internal sealed class RealtimeTestHost : IAsyncDisposable
{
    private readonly WebApplicationFactory<Program> _host;
    private readonly Uri _endpoint;

    public RealtimeTestHost(GhaylWebApplicationFactory factory)
    {
        _host = factory.WithWebHostBuilder(_ => { });
        _host.UseKestrel(0);
        using var origin = _host.CreateClient();
        _endpoint = new Uri(origin.BaseAddress!, "/api/v1/realtime/hub");
        _endpoint.IsLoopback.ShouldBeTrue();
    }

    public HttpClient CreateClient(string? accessToken, string tenant = TestConstants.RootTenantId)
    {
        var client = _host.CreateClient();
        if (accessToken is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }
        client.DefaultRequestHeaders.Add("tenant", tenant);
        return client;
    }

    public RealtimeTestSocket CreateSocket(string? accessToken, string tenant = TestConstants.RootTenantId) =>
        RealtimeTestSocket.Create(_endpoint, accessToken, tenant);

    public async Task<RealtimeTestSocket> ConnectAsync(string accessToken, string tenant = TestConstants.RootTenantId)
    {
        var socket = CreateSocket(accessToken, tenant);
        try
        {
            await socket.StartAndWaitForServerAsync();
            return socket;
        }
        catch
        {
            await socket.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync() =>
        await _host.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(60));
}

/// <summary>
/// Use a duplex WebSocket instead of racing an outstanding TestServer long poll
/// during shutdown. Bound each lifecycle operation independently of event assertions.
/// </summary>
internal sealed class RealtimeTestSocket : IAsyncDisposable
{
    private static readonly TimeSpan TransportTimeout = TimeSpan.FromSeconds(30);
    private RealtimeTestSocket(HubConnection connection) => Connection = connection;

    public HubConnection Connection { get; }

    public static RealtimeTestSocket Create(Uri endpoint, string? accessToken = null, string? tenant = null)
    {
        endpoint.IsLoopback.ShouldBeTrue();
        var hub = new HubConnectionBuilder()
            .WithUrl(endpoint, options =>
            {
                options.SkipNegotiation = true;
                options.Transports = HttpTransportType.WebSockets;
                if (accessToken is not null)
                {
                    options.AccessTokenProvider = () => Task.FromResult<string?>(accessToken);
                }
                if (tenant is not null)
                {
                    options.Headers["tenant"] = tenant;
                }
            })
            .Build();
        return new RealtimeTestSocket(hub);
    }

    public Task StartAsync() => RunBoundedAsync(Connection.StartAsync);
    public Task StopAsync() => RunBoundedAsync(Connection.StopAsync);
    internal Task StartAndWaitForServerAsync() => RunBoundedAsync(Connection.StartAndWaitForServerAsync);

    private static async Task RunBoundedAsync(Func<CancellationToken, Task> operation)
    {
        using var timeout = new CancellationTokenSource(TransportTimeout);
        await operation(timeout.Token).WaitAsync(TransportTimeout);
    }

    public async ValueTask DisposeAsync() =>
        await Connection.DisposeAsync().AsTask().WaitAsync(TransportTimeout);
}
