using System.Security.Claims;
using System.Text.Json;
using GhaylStack.Framework.Web.Idempotency;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace GhaylStack.Framework.Tests.Web;

public sealed class IdempotencyHttpScopeTests : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly RequestDelegate _post;
    private readonly IDatabase _leases = Substitute.For<IDatabase>();
    private readonly string _key = Guid.NewGuid().ToString("N");
    private Func<IDistributedCache>? _store;
    private int _writes;

    public IdempotencyHttpScopeTests()
    {
        var redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase().Returns(_leases);
        _leases.LockTakeAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan>())
            .Returns(true);
        _leases.LockReleaseAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>()).Returns(true);

        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration["CachingOptions:Redis"] = "cache.invalid:6379";
        builder.Services.AddSingleton(redis).AddSingleton<MemoryDistributedCache>()
            .AddScoped<IDistributedCache>(provider => _store?.Invoke() ?? provider.GetRequiredService<MemoryDistributedCache>())
            .AddGhaylIdempotency(builder.Configuration);
        _app = builder.Build();
        _post = new ApplicationBuilder(_app.Services).UseRouting().UseEndpoints(routes =>
            routes.MapPost("/receipts/{order:int}", (int order, CancellationToken ct) =>
            {
                Assert.False(ct.CanBeCanceled);
                int revision = Interlocked.Increment(ref _writes);
                return Results.Created($"/receipts/{order}", new { order, revision });
            }).WithIdempotency(TimeSpan.FromMinutes(11))).Build();
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    [Fact]
    public async Task CacheActivationFailureIsRetryableAndDoesNotAcquireALease()
    {
        _store = () => throw new InvalidOperationException("Synthetic cache activation failure.");
        AssertProblem(await PostAsync(Account("acme", "writer")), StatusCodes.Status503ServiceUnavailable);
        Assert.Equal(0, _writes);
        await _leases.DidNotReceive().LockTakeAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public async Task ACommittedWriteRetainsItsLeaseEvenIfExtensionCannotBeConfirmed(bool? extended)
    {
        var cache = Substitute.For<IDistributedCache>();
        _store = () => cache;
        cache.SetAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<DistributedCacheEntryOptions>(), CancellationToken.None)
            .Returns(Task.FromException(new IOException("Synthetic persistence failure.")));
        RedisKey lockName = default;
        RedisValue owner = default;
        _leases.LockTakeAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan>())
            .Returns(call =>
            {
                lockName = call.Arg<RedisKey>();
                owner = call.Arg<RedisValue>();
                return true;
            }, _ => false);
        _leases.LockExtendAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan>())
            .Returns(extended.HasValue ? Task.FromResult(extended.Value) : Task.FromException<bool>(new TimeoutException()));

        var actor = Account("acme", "writer");
        AssertCreated(await PostAsync(actor), 1, replay: false);
        Assert.False(owner.IsNullOrEmpty);
        await _leases.Received(1).LockExtendAsync(lockName, owner, TimeSpan.FromMinutes(11));
        AssertProblem(await PostAsync(actor), StatusCodes.Status409Conflict);
        await _leases.DidNotReceive().LockReleaseAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>());
        Assert.Equal(1, _writes);
    }

    [Fact]
    public async Task OutageContentionAndRecoveryGiveDistinctHttpResultsAndOnlyOneMutation()
    {
        var actor = Account("acme", "writer");
        var providerFailure = Task.FromException<bool>(new TimeoutException("Reservation unavailable."));
        _leases.LockTakeAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan>())
            .Returns(providerFailure, Task.FromResult(false), Task.FromResult(true), providerFailure);

        var unavailable = await PostAsync(actor);
        AssertProblem(unavailable, StatusCodes.Status503ServiceUnavailable);
        Assert.Equal(0, _writes);

        var busy = await PostAsync(actor);
        AssertProblem(busy, StatusCodes.Status409Conflict);
        Assert.Equal("Idempotency.RequestInProgress", busy.Body.GetProperty("code").GetString());
        Assert.Equal(0, _writes);
        await _leases.DidNotReceive().LockReleaseAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>());

        var committed = await PostAsync(actor);
        AssertCreated(committed, 1, replay: false);
        AssertCreated(await PostAsync(actor), 1, replay: true);
        AssertProblem(await PostAsync(actor, order: 73), StatusCodes.Status503ServiceUnavailable, order: 73);
        Assert.Equal(1, _writes);
        await _leases.Received(1).LockReleaseAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>());
    }

    [Fact]
    public async Task OnlyTheFirstAuthenticatedIdentityCanSupplyBothSubjectAndTenant()
    {
        var target = Account("acme", "writer");
        var unrelated = Account("globex", "writer");
        var unverified = new ClaimsIdentity(unrelated.Claims);
        AssertCreated(await PostAsync(target), 1, replay: false);
        AssertCreated(await PostAsync(unrelated), 2, replay: false);

        var combined = new ClaimsPrincipal([unverified, target.Identities.Single(), unrelated.Identities.Single()]);
        AssertCreated(await PostAsync(combined), 1, replay: true);

        var tenantOnly = new ClaimsIdentity([new Claim("tenant", "acme")], "test");
        var subjectOnly = new ClaimsIdentity([new Claim("sub", "writer")], "test");
        AssertProblem(await PostAsync(new ClaimsPrincipal([tenantOnly, subjectOnly])),
            StatusCodes.Status503ServiceUnavailable);
        Assert.Equal(2, _writes);

        // The later tenant claim must not complete the first authenticated identity.
        var withoutTenant = new ClaimsPrincipal([subjectOnly, tenantOnly]);
        AssertCreated(await PostAsync(withoutTenant), 3, replay: false);
        AssertCreated(await PostAsync(new ClaimsPrincipal(subjectOnly)), 3, replay: true);
        AssertCreated(await PostAsync(target), 1, replay: true);
        Assert.Equal(3, _writes);
    }

    private async Task<Reply> PostAsync(ClaimsPrincipal principal, int order = 42)
    {
        using var scope = _app.Services.CreateScope();
        using var body = new MemoryStream();
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var http = new DefaultHttpContext
        {
            User = principal,
            RequestAborted = abort.Token,
            RequestServices = scope.ServiceProvider,
        };
        http.Request.Method = HttpMethods.Post;
        http.Request.Path = $"/receipts/{order}";
        http.Request.Headers["Idempotency-Key"] = _key;
        http.Request.Headers["tenant"] = "globex";
        http.Response.Body = body;
        await _post(http);
        Assert.Equal(abort.Token, http.RequestAborted);
        Assert.Same(body, http.Response.Body);
        return new(http.Response.StatusCode, http.Response.Headers, JsonSerializer.Deserialize<JsonElement>(body.ToArray()));
    }

    private static ClaimsPrincipal Account(string tenant, string subject) =>
        new(new ClaimsIdentity([new Claim("tenant", tenant), new Claim("sub", subject)], "test"));

    private static void AssertProblem(Reply response, int status, int order = 42)
    {
        Assert.Equal(status, response.Status);
        Assert.Equal(status, response.Body.GetProperty("status").GetInt32());
        Assert.Equal($"/receipts/{order}", response.Body.GetProperty("instance").GetString());
        Assert.Equal("1", response.Headers.RetryAfter.ToString());
        Assert.False(response.Headers.ContainsKey("Idempotency-Replayed"));
    }

    private static void AssertCreated(Reply response, int revision, bool replay)
    {
        Assert.Equal(StatusCodes.Status201Created, response.Status);
        Assert.Equal(42, response.Body.GetProperty("order").GetInt32());
        Assert.Equal(revision, response.Body.GetProperty("revision").GetInt32());
        Assert.Equal("/receipts/42", response.Headers.Location.ToString());
        Assert.Equal(replay ? "true" : "", response.Headers["Idempotency-Replayed"].ToString());
        Assert.False(response.Headers.ContainsKey("Retry-After"));
    }

    private sealed record Reply(int Status, IHeaderDictionary Headers, JsonElement Body);
}
