using System.Collections.Concurrent;
using GhaylStack.Framework.Web.Realtime;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Testcontainers.Redis;

namespace Integration.Tests.Tests.Caching;

public sealed class RealtimeBackplaneTests
{
    // Exercise the actual Redis lifetime manager with a transport-only hub. The application
    // hub's authorization and tenant membership checks have separate integration coverage.
    [Theory]
    [InlineData(null, "")]
    [InlineData("portal:prod", "portal:prod:")]
    public async Task Replicas_Deliver_After_Reconnect_Within_The_Same_Namespace(string? first, string second)
    {
        await using var redis = new RedisBuilder("valkey/valkey:9.2.1-alpine").Build();
        await redis.StartAsync();
        var address = redis.GetConnectionString();
        await using var sender = BuildReplica(address, first);
        await using var receiver = BuildReplica(address, second);
        await using var otherApp = BuildReplica(address, "other:prod");
        await sender.StartAsync();
        await receiver.StartAsync();
        await otherApp.StartAsync();

        var source = sender.Services.GetRequiredService<IHubContext<ProbeHub>>();
        var other = otherApp.Services.GetRequiredService<IHubContext<ProbeHub>>();
        await using var client = new HubConnectionBuilder()
            .WithUrl(new Uri(receiver.GetTestServer().BaseAddress, "/probe"), options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => receiver.GetTestServer().CreateHandler();
            })
            .Build();

        var received = new ConcurrentQueue<string>();
        using var delivered = new SemaphoreSlim(0);
        using var subscription = client.On<string>("notice", value =>
        {
            received.Enqueue(value);
            delivered.Release();
        });

        foreach (var message in new[] { "connected", "reconnected" })
        {
            await client.StartAsync();
            await client.InvokeAsync("Join");
            await other.Clients.Group("tenant:a").SendAsync("notice", "other application");
            await source.Clients.Group("tenant:b").SendAsync("notice", "other tenant group");
            await source.Clients.Group("tenant:a").SendAsync("notice", message);
            (await delivered.WaitAsync(TimeSpan.FromSeconds(15))).ShouldBeTrue();
            await client.StopAsync();
        }

        received.ToArray().ShouldBe(new[] { "connected", "reconnected" });
    }

    private static WebApplication BuildReplica(string redis, string? prefix)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CachingOptions:Redis"] = redis,
            ["CachingOptions:KeyPrefix"] = prefix,
        });
        builder.Services.AddHeroRealtime(builder.Configuration);
        var app = builder.Build();
        app.MapHub<ProbeHub>("/probe");
        return app;
    }

    public sealed class ProbeHub : Hub
    {
        public Task Join() => Groups.AddToGroupAsync(Context.ConnectionId, "tenant:a");
    }
}
