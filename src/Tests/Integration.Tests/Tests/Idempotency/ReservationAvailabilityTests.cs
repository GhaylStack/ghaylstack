using GhaylStack.Framework.Web.Idempotency;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace Integration.Tests.Tests.Idempotency;

public sealed class ReservationAvailabilityTests
{
    [Fact]
    public async Task ReservationOutagePreventsMutationAndSuppliesRetryDelay()
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        budget.CancelAfter(TimeSpan.FromMinutes(2));
        var ct = budget.Token;
        await using var service = new RedisBuilder("valkey/valkey:9.2.1-alpine").Build();
        await service.StartAsync(ct);
        var connection = ConfigurationOptions.Parse(service.GetConnectionString());
        connection.BacklogPolicy = BacklogPolicy.FailFast;
        connection.AsyncTimeout = 2500;
        await using var redis = await ConnectionMultiplexer.ConnectAsync(connection).WaitAsync(ct);
        await redis.GetDatabase().PingAsync().WaitAsync(ct);

        // A real memory-backed response cache stays available while the external
        // lease service stops. This isolates failure of admission from a cache miss.
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<IConnectionMultiplexer>(redis);
        builder.Services.AddDistributedMemoryCache();
        builder.Services.AddGhaylIdempotency(builder.Configuration);
        await using var app = builder.Build();
        var writes = 0;
        app.MapPost("/write", () => Results.Ok(Interlocked.Increment(ref writes)))
            .AddEndpointFilter<IdempotencyEndpointFilter>();
        await app.StartAsync(ct);
        using var client = app.GetTestClient();

        var prior = Guid.NewGuid().ToString("N");
        using var accepted = await PostAsync(client, prior, ct);
        accepted.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await accepted.Content.ReadFromJsonAsync<int>(ct)).ShouldBe(1);
        await service.StopAsync(ct);
        var pending = Guid.NewGuid().ToString("N");
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var retry = await PostAsync(client, pending, ct);
            retry.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
            retry.Headers.RetryAfter?.Delta.ShouldBe(TimeSpan.FromSeconds(1));
            retry.Headers.Contains("Idempotency-Replayed").ShouldBeFalse();
            Volatile.Read(ref writes).ShouldBe(1);
        }

        // An already committed operation can still be replayed from the surviving store.
        using var replay = await PostAsync(client, prior, ct);
        replay.StatusCode.ShouldBe(HttpStatusCode.OK);
        replay.Headers.Contains("Idempotency-Replayed").ShouldBeTrue();
        (await replay.Content.ReadFromJsonAsync<int>(ct)).ShouldBe(1);
        Volatile.Read(ref writes).ShouldBe(1);

        using var unkeyed = await PostAsync(client, null, ct);
        unkeyed.StatusCode.ShouldBe(HttpStatusCode.OK);
        Volatile.Read(ref writes).ShouldBe(2);
    }

    private static async Task<HttpResponseMessage> PostAsync(
        HttpClient client, string? key, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/write");
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await client.SendAsync(request, cancellationToken);
    }
}
