using System.Text.Json;
using GhaylStack.Framework.Web.Sse;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using StackExchange.Redis;
using Xunit;

namespace GhaylStack.Framework.Tests.Realtime;

public sealed class SseDeliveryTests
{
    [Fact]
    public void ScopedDeliveryCountsEachTabAndNeverBorrowsAnotherTenantsSubject()
    {
        SseConnectionManager streams = new(NullLogger<SseConnectionManager>.Instance);
        var first = streams.Connect("writer", "acme");
        var second = streams.Connect("writer", "acme");
        var other = streams.Connect("writer", "globex");
        var teammate = streams.Connect("reader", "acme");
        SseEvent message = new("changed", "document");
        Assert.Equal(4, streams.ActiveConnections);
        Assert.Equal(2, streams.TrySend("acme", "writer", message));
        Assert.True(first.Reader.TryRead(out var delivered));
        Assert.Equal(message, delivered);
        Assert.True(second.Reader.TryRead(out _));
        Assert.False(other.Reader.TryRead(out _));
        Assert.False(teammate.Reader.TryRead(out _));
        Assert.Equal(0, streams.TrySend("writer", message));
        Assert.Equal(3, streams.Broadcast("acme", message));
        Assert.False(other.Reader.TryRead(out _));
        Assert.Equal(4, streams.BroadcastAll(message));
        Assert.True(other.Reader.TryRead(out _));
        streams.Disconnect(other.ConnectionId);
        streams.Disconnect(other.ConnectionId);
        Assert.Equal(3, streams.ActiveConnections);
        Assert.Equal(2, streams.TrySend("writer", message));
    }

    [Fact]
    public async Task SlowTabKeepsOnlyLastHundredMessagesAndCompletesOnClose()
    {
        SseConnectionManager streams = new(NullLogger<SseConnectionManager>.Instance);
        var tab = streams.Connect("slow", "acme");
        for (int i = 0; i < 120; i++)
        {
            Assert.Equal(1, streams.Broadcast("acme", new SseEvent("changed", i.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        }

        streams.Disconnect(tab.ConnectionId);
        for (int i = 20; i < 120; i++)
        {
            Assert.True(tab.Reader.TryRead(out var next));
            Assert.Equal(i.ToString(System.Globalization.CultureInfo.InvariantCulture), next.Data);
        }

        await tab.Reader.Completion.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        Assert.Equal(0, streams.ActiveConnections);
        Assert.Equal(0, streams.BroadcastAll(new SseEvent("changed", "")));
    }

    [Theory]
    [InlineData("ok\nretry: 0", "1")]
    [InlineData("ok", "1\revent: forged")]
    [InlineData("ok", "1\0id")]
    public void ControlCharactersCannotCreateAnotherField(string eventType, string id)
    {
        SseConnectionManager streams = new(NullLogger<SseConnectionManager>.Instance);
        var tab = streams.Connect("viewer", "acme");
        Assert.Throws<ArgumentException>(() => streams.Broadcast("acme", new SseEvent(eventType, "ok", id)));
        Assert.False(tab.Reader.TryRead(out _));
    }

    [Fact]
    public async Task LocalTicketCanBeRedeemedOnlyOnceEvenFromAnotherRequestScope()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        ServiceCollection services = new();
        services.AddLogging().AddDistributedMemoryCache().AddGhaylSse();
        using var root = services.BuildServiceProvider(validateScopes: true);
        using var issuing = root.CreateScope();
        using var consuming = root.CreateScope();
        var first = issuing.ServiceProvider.GetRequiredService<ISseTokenService>();
        var second = consuming.ServiceProvider.GetRequiredService<ISseTokenService>();
        Assert.NotSame(first, second);
        Assert.Same(issuing.ServiceProvider.GetRequiredService<SseConnectionManager>(),
            consuming.ServiceProvider.GetRequiredService<SseConnectionManager>());
        Guid id = await first.IssueAsync("analyst", "acme", token).ConfigureAwait(true);
        Assert.NotEqual(Guid.Empty, id);
        var cache = root.GetRequiredService<IDistributedCache>();
        byte[]? payload = await cache.GetAsync($"sse:tok:{id:N}", token).ConfigureAwait(true);
        Assert.NotNull(payload);
        var expected = new SsePrincipal("analyst", "acme");
        Assert.Equal(expected, JsonSerializer.Deserialize<SsePrincipal>(payload));

        TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<SsePrincipal?>[] attempts = [.. Enumerable.Range(0, 64).Select(async index =>
        {
            await start.Task.ConfigureAwait(true);
            return await (index % 2 == 0 ? first : second).ConsumeAsync(id, token).ConfigureAwait(true);
        })];
        start.SetResult();
        var results = await Task.WhenAll(attempts).ConfigureAwait(true);
        Assert.Equal(expected, Assert.Single(results, result => result is not null));
        Assert.Null(await second.ConsumeAsync(id, token).ConfigureAwait(true));
    }

    [Fact]
    public async Task TicketHasThirtySecondAbsoluteLifetimeAndInvalidDataFailsClosed()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var cache = Substitute.For<IDistributedCache>();
        ServiceCollection services = new();
        services.AddSingleton(cache).AddGhaylSse();
        using var root = services.BuildServiceProvider(validateScopes: true);
        using var scope = root.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ISseTokenService>();
        Guid id = await service.IssueAsync("viewer", "globex", token).ConfigureAwait(true);
        string key = $"sse:tok:{id:N}";
        await cache.Received(1).SetAsync(key, Arg.Any<byte[]>(),
            Arg.Is<DistributedCacheEntryOptions>(options =>
                options.AbsoluteExpirationRelativeToNow == TimeSpan.FromSeconds(30) &&
                options.SlidingExpiration == null), token).ConfigureAwait(true);
        cache.GetAsync(key, token).Returns("{"u8.ToArray());
        Assert.Null(await service.ConsumeAsync(id, token).ConfigureAwait(true));
        await cache.Received(1).RemoveAsync(key, token).ConfigureAwait(true);
    }

    [Fact]
    public async Task TwoIndependentWorkersMustWinTheSameAtomicTicketClaim()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        Guid id = Guid.NewGuid();
        var redis = Substitute.For<IConnectionMultiplexer>();
        var database = Substitute.For<IDatabase>();
        redis.GetDatabase().Returns(database);
        HashSet<string> markers = new(StringComparer.Ordinal);
        database.StringSetAsync(Arg.Any<RedisKey>(), 1, TimeSpan.FromSeconds(60), When.NotExists)
            .Returns(call => markers.Add(call.ArgAt<RedisKey>(0).ToString()));
        using var left = Worker(redis, id);
        using var right = Worker(redis, id);
        using var first = left.CreateScope();
        using var second = right.CreateScope();
        var winner = first.ServiceProvider.GetRequiredService<ISseTokenService>();
        var loser = second.ServiceProvider.GetRequiredService<ISseTokenService>();
        Assert.NotNull(await winner.ConsumeAsync(id, token).ConfigureAwait(true));
        Assert.Null(await loser.ConsumeAsync(id, token).ConfigureAwait(true));
        Assert.Single(markers);
    }

    private static ServiceProvider Worker(IConnectionMultiplexer redis, Guid id)
    {
        // Both replicas can still read an old copy. Only the shared Redis claim decides the winner.
        var cache = Substitute.For<IDistributedCache>();
        cache.GetAsync($"sse:tok:{id:N}", Arg.Any<CancellationToken>())
            .Returns(JsonSerializer.SerializeToUtf8Bytes(new SsePrincipal("viewer", "acme")));
        ServiceCollection services = new();
        services.AddSingleton(redis).AddSingleton(cache).AddGhaylSse();
        return services.BuildServiceProvider(validateScopes: true);
    }
}
