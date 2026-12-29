using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Web.Idempotency;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using Xunit;

namespace GhaylStack.Framework.Tests.Web;

public sealed class IndependentReservationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task UnkeyedRequestsKeepTheirBoundTokenAndSkipCoordination(string? key)
    {
        using var host = new LocalHost(failReservation: true);
        using var cancellation = new CancellationTokenSource();
        using var request = host.CreateWithToken(key, cancellation.Token);
        var result = await request.InvokeAsync(invocation =>
        {
            Assert.Equal(cancellation.Token, invocation.GetArgument<CancellationToken>(0));
            return ValueTask.FromResult<object?>("unchanged");
        });
        Assert.Equal("unchanged", result);
        Assert.Equal(0, host.Cache.Reads);
    }

    [Fact]
    public async Task ExcessiveKeyIsRejectedWithoutReadingCache()
    {
        using var host = new LocalHost();
        using var request = host.Create(new string('a', 129));
        var result = await request.InvokeAsync(Unexpected);
        await Assert.IsAssignableFrom<IResult>(result).ExecuteAsync(request.Http);
        Assert.Equal(400, request.Http.Response.StatusCode);
        using var problem = JsonDocument.Parse(request.Body.ToArray());
        Assert.Equal("Invalid Idempotency-Key", problem.RootElement.GetProperty("title").GetString());
        Assert.Equal("/orders", problem.RootElement.GetProperty("instance").GetString());
        Assert.Equal(0, host.Cache.Reads);
    }

    [Fact]
    public async Task MissingStoreOrUnresolvedAuthenticatedIdentityDoesNotFallBackToUnkeyedExecution()
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        using var unavailable = new ProbeRequest(services, "request", TestContext.Current.CancellationToken);
        Assert.Equal(503, Status(await unavailable.InvokeAsync(Unexpected)));
        Assert.Equal("1", unavailable.Http.Response.Headers.RetryAfter.ToString());

        using var host = new LocalHost();
        using var anonymous = host.Create();
        await anonymous.InvokeAsync(_ => ValueTask.FromResult<object?>("public"));
        using var unresolved = host.Create();
        unresolved.Http.User = new ClaimsPrincipal(new ClaimsIdentity("isolated"));
        Assert.Equal(503, Status(await unresolved.InvokeAsync(Unexpected)));
        Assert.Empty(unresolved.Body.ToArray());
    }

    [Fact]
    public async Task RepeatedHeadersCannotCollideWithASingleCommaDelimitedKey()
    {
        using var host = new LocalHost();
        using var request = host.Create();
        request.Http.Request.Headers["Idempotency-Key"] = new Microsoft.Extensions.Primitives.StringValues(["one", "two"]);
        Assert.Equal(400, Status(await request.InvokeAsync(Unexpected)));
        Assert.Equal(0, host.Cache.Reads);
    }

    [Fact]
    public async Task CompletedResultWinsTheRaceAfterTheInitialMiss()
    {
        using var host = new LocalHost();
        using var request = host.Create();
        host.Cache.CompleteOnSecondRead = true;
        await request.InvokeAsync(Unexpected);
        Assert.Equal("prior", request.Text);
        Assert.Equal("true", request.Http.Response.Headers["Idempotency-Replayed"].ToString());
        Assert.Equal(2, host.Cache.Reads);
        Assert.Equal(0, host.Cache.Writes);
    }

    [Fact]
    public async Task SettledReplayKeepsBytesStatusAndOnlyAllowlistedHeaders()
    {
        using var host = new LocalHost();
        var key = Guid.NewGuid().ToString("N");
        var calls = 0;
        using var first = host.Create(key);
        first.Http.Request.Headers["tenant"] = "untrusted";
        first.Http.Request.RouteValues["zone"] = "east";
        first.Http.Request.RouteValues["code"] = "15";
        first.Http.Request.RouteValues["optional"] = null;
        first.Http.SetEndpoint(BuildEndpoint());
        await first.InvokeAsync(context =>
        {
            calls++;
            var headers = context.HttpContext.Response.Headers;
            headers.ETag = "\"new\"";
            headers["Set-Cookie"] = "session=synthetic";
            headers["X-Private"] = "internal";
            return ValueTask.FromResult<object?>(Results.Created("/orders/15", new { name = "طلب" }));
        });
        Assert.Equal(TimeSpan.FromSeconds(15), host.Cache.LastLifetime);
        Assert.Equal($"idem:t:global:anon:POST:/orders/{{code:int}}[code=15&zone=east]:{key}", host.Cache.OnlyKey);
        using var replay = host.Create(key);
        replay.Http.Request.QueryString = new QueryString("?trace=1");
        replay.Http.Request.RouteValues["code"] = "15";
        replay.Http.Request.RouteValues["zone"] = "east";
        replay.Http.SetEndpoint(BuildEndpoint());
        await replay.InvokeAsync(Unexpected);
        Assert.Equal(1, calls);
        Assert.Equal(201, replay.Http.Response.StatusCode);
        Assert.Equal(first.Body.ToArray(), replay.Body.ToArray());
        Assert.Equal(first.Http.Response.ContentType, replay.Http.Response.ContentType);
        Assert.Equal("/orders/15", replay.Http.Response.Headers.Location.ToString());
        Assert.Equal("\"new\"", replay.Http.Response.Headers.ETag.ToString());
        Assert.False(replay.Http.Response.Headers.ContainsKey("Set-Cookie"));
        Assert.False(replay.Http.Response.Headers.ContainsKey("X-Private"));
        Assert.Equal("true", replay.Http.Response.Headers["Idempotency-Replayed"].ToString());

        static Endpoint BuildEndpoint() => new RouteEndpoint(
            _ => Task.CompletedTask,
            RoutePatternFactory.Parse("/orders/{code:int}"),
            0, new EndpointMetadataCollection(new IdempotentEndpointMetadata(TimeSpan.FromSeconds(15))), "orders");
    }

    [Theory]
    [InlineData("a:b", "c", "a", "b:c")]
    [InlineData("~v2~a", "c", "a", "~v2~c")]
    [InlineData("tenant", "a", "tenant", "b")]
    [InlineData("one", "a", "two", "a")]
    [InlineData("global", "anon", null, null)]
    [InlineData("same", "anon", null, null)]
    public async Task DifferentScopesNeverShareAnEntry(string? tenant, string? actor, string? otherTenant, string? otherActor)
    {
        using var host = new LocalHost();
        var key = Guid.NewGuid().ToString("N");
        using var first = host.Create(key);
        first.Authenticate(tenant, actor);
        await first.InvokeAsync(_ => ValueTask.FromResult<object?>("one"));
        using var second = host.Create(key);
        second.Authenticate(otherTenant, otherActor);
        await second.InvokeAsync(_ => ValueTask.FromResult<object?>("two"));
        using var replay = host.Create(key);
        replay.Authenticate(tenant, actor);
        await replay.InvokeAsync(Unexpected);
        Assert.Equal("one", replay.Text);
        Assert.Equal("two", second.Text);
        Assert.Equal(2, host.Cache.Writes);
    }

    [Fact]
    public async Task RouteComponentsCannotMasqueradeAsEachOther()
    {
        using var host = new LocalHost();
        var key = Guid.NewGuid().ToString("N");
        using var first = host.Create(key);
        first.Http.Request.RouteValues["a"] = "x&b=y";
        await first.InvokeAsync(_ => ValueTask.FromResult<object?>("one"));
        using var other = host.Create(key);
        other.Http.Request.RouteValues["a"] = "x";
        other.Http.Request.RouteValues["b"] = "y";
        await other.InvokeAsync(_ => ValueTask.FromResult<object?>("two"));
        Assert.Equal("two", other.Text);
        Assert.Equal(2, host.Cache.Writes);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public async Task CoordinationFailureNeverStartsABusinessOperation(
        bool failReservation, bool failReads, bool missingConfiguredConnection)
    {
        using var host = new LocalHost(failReservation, missingConfiguredConnection);
        host.Cache.FailReads = failReads;
        using var request = host.Create();
        var calls = 0;
        var result = await request.InvokeAsync(_ =>
        {
            calls++;
            return ValueTask.FromResult<object?>("forbidden");
        });
        Assert.Equal(503, Status(result));
        Assert.Equal("1", request.Http.Response.Headers.RetryAfter.ToString());
        Assert.Equal(0, calls);
        Assert.Equal(0, host.Cache.Writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompletedOperationSurvivesCacheFailureAndIsNotRepeated(bool providerTimeout)
    {
        using var host = new LocalHost();
        host.Cache.FailWrites = true;
        host.Cache.CancelWrites = providerTimeout;
        var key = Guid.NewGuid().ToString("N");
        var calls = 0;
        using var first = host.Create(key);
        await first.InvokeAsync(_ =>
        {
            calls++;
            return ValueTask.FromResult<object?>("committed");
        });
        Assert.Equal("committed", first.Text);
        Assert.Equal(200, first.Http.Response.StatusCode);
        Assert.Equal("text/plain; charset=utf-8", first.Http.Response.ContentType);
        host.Cache.FailWrites = false;
        host.Clock.Advance(TimeSpan.FromMinutes(2));
        using var retry = host.Create(key);
        Assert.Equal(409, Status(await retry.InvokeAsync(Unexpected)));
        Assert.Equal(1, calls);
        host.Clock.Advance(TimeSpan.FromDays(1));
        using var expired = host.Create(key);
        await expired.InvokeAsync(_ => ValueTask.FromResult<object?>("new operation"));
        Assert.Equal("new operation", expired.Text);
    }

    [Fact]
    public async Task LateOwnerCannotReleaseOrOverwriteTheNewerReservation()
    {
        using var firstHost = new LocalHost();
        using var secondHost = new LocalHost(cache: firstHost.Cache, clock: firstHost.Clock);
        var key = Guid.NewGuid().ToString("N");
        var firstSignal = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondSignal = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var first = firstHost.Create(key);
        var stale = first.InvokeAsync(_ => new(firstSignal.Task)).AsTask();
        Assert.False(stale.IsCompleted);
        firstHost.Clock.Advance(TimeSpan.FromMinutes(2));
        using var second = secondHost.Create(key);
        var current = second.InvokeAsync(_ => new(secondSignal.Task)).AsTask();
        Assert.False(current.IsCompleted);
        firstSignal.SetResult("stale");
        await stale.ConfigureAwait(true);
        using var conflicting = firstHost.Create(key);
        var result = await conflicting.InvokeAsync(Unexpected);
        Assert.Equal(409, Status(result));
        Assert.Equal("1", conflicting.Http.Response.Headers.RetryAfter.ToString());
        await Assert.IsAssignableFrom<IResult>(result).ExecuteAsync(conflicting.Http);
        using var problem = JsonDocument.Parse(conflicting.Body.ToArray());
        Assert.Equal("Idempotency.RequestInProgress", problem.RootElement.GetProperty("code").GetString());
        secondSignal.SetResult("settled");
        await current.ConfigureAwait(true);
        using var replay = firstHost.Create(key);
        await replay.InvokeAsync(Unexpected);
        Assert.Equal("settled", replay.Text);
        Assert.Equal(1, firstHost.Cache.Writes);
    }

    [Fact]
    public async Task DisconnectAfterAcceptanceDoesNotCancelWorkOrPersistedResult()
    {
        using var host = new LocalHost();
        using var cancellation = new CancellationTokenSource();
        var key = Guid.NewGuid().ToString("N");
        using var request = host.CreateWithToken(key, cancellation.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.InvokeAsync(async context =>
        {
            await cancellation.CancelAsync().ConfigureAwait(true);
            Assert.False(context.GetArgument<CancellationToken>(0).IsCancellationRequested);
            Assert.False(context.HttpContext.RequestAborted.IsCancellationRequested);
            return new { accepted = true };
        }).AsTask());
        Assert.Equal(cancellation.Token, request.Http.RequestAborted);
        Assert.Equal(cancellation.Token, request.Invocation.GetArgument<CancellationToken>(0));
        Assert.Same(request.Body, request.Http.Response.Body);
        Assert.False(host.Cache.WriteToken.CanBeCanceled);
        using var retry = host.Create(key);
        await retry.InvokeAsync(Unexpected);
        Assert.Equal("{\"accepted\":true}", retry.Text);
        Assert.Equal(1, host.Cache.Writes);
    }

    [Fact]
    public async Task AlreadyCanceledLookupDoesNotInvokeHandler()
    {
        using var host = new LocalHost();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        using var request = host.CreateWithToken("request", cancellation.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.InvokeAsync(Unexpected).AsTask());
        Assert.Equal(0, host.Cache.Writes);
    }

    [Fact]
    public async Task ErrorsAndPartialResponsesNeverSettleAKey()
    {
        using var host = new LocalHost();
        var key = Guid.NewGuid().ToString("N");
        using var cancellation = new CancellationTokenSource();
        using var fault = host.CreateWithToken(key, cancellation.Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fault.InvokeAsync(_ => throw new InvalidOperationException("interrupted")).AsTask());
        Assert.Same(fault.Body, fault.Http.Response.Body);
        Assert.Equal(cancellation.Token, fault.Http.RequestAborted);
        Assert.Equal(cancellation.Token, fault.Invocation.GetArgument<CancellationToken>(0));
        using var failed = host.Create(key);
        await failed.InvokeAsync(_ => ValueTask.FromResult<object?>(Results.StatusCode(422)));
        Assert.Equal(422, failed.Http.Response.StatusCode);
        using var streamed = host.Create(key);
        var direct = await streamed.InvokeAsync(async context =>
        {
            await context.HttpContext.Response.Body.WriteAsync("partial"u8.ToArray(), TestContext.Current.CancellationToken).ConfigureAwait(true);
            return null;
        });
        Assert.Same(Results.Empty, direct);
        await Assert.IsAssignableFrom<IResult>(direct).ExecuteAsync(streamed.Http);
        Assert.Equal("partial", streamed.Text);
        Assert.Equal(0, host.Cache.Writes);
        using var good = host.Create(key);
        await good.InvokeAsync(_ => ValueTask.FromResult<object?>(null));
        Assert.Equal(1, host.Cache.Writes);
        using var replay = host.Create(key);
        await replay.InvokeAsync(Unexpected);
        Assert.Empty(replay.Body.ToArray());
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("{\"statusCode\":200}")]
    [InlineData("{\"statusCode\":500,\"body\":\"\"}")]
    [InlineData("{\"statusCode\":200,\"body\":null}")]
    public async Task MalformedEntriesAreMisses(string content)
    {
        using var host = new LocalHost();
        host.Cache.Forced = Encoding.UTF8.GetBytes(content);
        using var request = host.Create();
        await request.InvokeAsync(_ => ValueTask.FromResult<object?>("fresh"));
        Assert.Equal("fresh", request.Text);
        Assert.Equal(1, host.Cache.Writes);
    }

    private static int? Status(object? value) => Assert.IsAssignableFrom<IStatusCodeHttpResult>(value).StatusCode;

    private static ValueTask<object?> Unexpected(EndpointFilterInvocationContext invocation) =>
        throw new InvalidOperationException("Unexpected handler invocation.");

    private sealed class LocalHost : IDisposable
    {
        private readonly ServiceProvider _services;
        private readonly ConfigurationManager _configuration = new();

        internal LocalHost(bool failReservation = false, bool missingConfiguredConnection = false,
            ProbeCache? cache = null, TestClock? clock = null)
        {
            Cache = cache ?? new ProbeCache();
            Clock = clock ?? new TestClock();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IDistributedCache>(Cache);
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IConfiguration>(_configuration);
            if (missingConfiguredConnection)
            {
                _configuration["CachingOptions:Redis"] = "configured";
            }

            if (failReservation)
            {
                services.AddSingleton<IConnectionMultiplexer>(_ => throw new InvalidOperationException("offline"));
            }

            _services = services.BuildServiceProvider();
        }

        internal ProbeCache Cache { get; }
        internal TestClock Clock { get; }

        internal ProbeRequest Create(string? key = "request")
            => new(_services, key, TestContext.Current.CancellationToken);

        internal ProbeRequest CreateWithToken(string? key, CancellationToken token)
            => new(_services, key, token);

        public void Dispose()
        {
            _services.Dispose();
            ((IDisposable)_configuration).Dispose();
        }
    }

    private sealed class ProbeRequest : IDisposable
    {
        internal ProbeRequest(IServiceProvider services, string? key, CancellationToken token)
        {
            Http = new DefaultHttpContext { RequestServices = services, RequestAborted = token };
            Http.Request.Method = HttpMethods.Post;
            Http.Request.Path = "/orders";
            Http.Response.Body = Body;
            if (key is not null)
            {
                Http.Request.Headers["Idempotency-Key"] = key;
            }

            Invocation = EndpointFilterInvocationContext.Create(Http, token);
        }

        internal HttpContext Http { get; }
        internal MemoryStream Body { get; } = new();
        internal string Text => Encoding.UTF8.GetString(Body.ToArray());
        internal EndpointFilterInvocationContext Invocation { get; }

        internal void Authenticate(string? tenant, string? subject)
        {
            if (subject is not null && tenant is not null)
            {
                Http.User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, subject), new Claim("sub", subject), new Claim(ClaimConstants.Tenant, tenant)],
                    "isolated"));
            }
        }

        internal ValueTask<object?> InvokeAsync(EndpointFilterDelegate next)
            => new IdempotencyEndpointFilter().InvokeAsync(Invocation, next);

        public void Dispose() => Body.Dispose();
    }

    private sealed class TestClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        internal void Advance(TimeSpan elapsed) => Interlocked.Add(ref _ticks, elapsed.Ticks);
    }

    private sealed class ProbeCache : IDistributedCache
    {
        private readonly ConcurrentDictionary<string, byte[]> _entries = new(StringComparer.Ordinal);
        internal string OnlyKey => Assert.Single(_entries.Keys);
        internal int Reads { get; private set; }
        internal int Writes { get; private set; }
        internal bool FailReads { get; set; }
        internal bool FailWrites { get; set; }
        internal bool CancelWrites { get; set; }
        internal bool CompleteOnSecondRead { get; set; }
        internal byte[]? Forced { get; set; }
        internal CancellationToken WriteToken { get; private set; }
        internal TimeSpan? LastLifetime { get; private set; }

        public Task<byte[]?> GetAsync(string key, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            Reads++;
            if (FailReads)
            {
                throw new IOException("offline");
            }

            if (CompleteOnSecondRead && Reads == 2)
            {
                _entries[key] = "{\"statusCode\":200,\"contentType\":\"text/plain\",\"body\":\"cHJpb3I=\"}"u8.ToArray();
            }

            return Task.FromResult(Forced ?? _entries.GetValueOrDefault(key));
        }

        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
        {
            Writes++;
            WriteToken = token;
            LastLifetime = options.AbsoluteExpirationRelativeToNow;
            if (FailWrites)
            {
                if (CancelWrites)
                {
                    throw new TaskCanceledException("provider timeout");
                }

                throw new IOException("offline");
            }

            _entries[key] = value;
            return Task.CompletedTask;
        }

        public byte[]? Get(string key) => throw new NotSupportedException();
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw new NotSupportedException();
        public void Refresh(string key) => throw new NotSupportedException();
        public Task RefreshAsync(string key, CancellationToken token = default) => throw new NotSupportedException();
        public void Remove(string key) => throw new NotSupportedException();
        public Task RemoveAsync(string key, CancellationToken token = default) => throw new NotSupportedException();
    }
}
