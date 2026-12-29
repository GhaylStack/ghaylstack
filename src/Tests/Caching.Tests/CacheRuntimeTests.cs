using System.ComponentModel;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Internal;
using Xunit;

namespace GhaylStack.Framework.Caching.Tests.Independent;

public sealed class CacheRuntimeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SameSubjectAndOldPermissionValueCannotPopulateAnotherAddress()
    {
        using var config = new ConfigurationManager();
        var services = new ServiceCollection().AddGhaylCaching(config);
        using var first = services.BuildServiceProvider();
        using var other = services.BuildServiceProvider();
        var cache = first.GetRequiredService<HybridCache>();
        var legacy = CacheKeys.UserPermissions("usr:1");
        var home = CacheKeys.UserPermissions("A", "usr:1");
        var alternate = CacheKeys.UserPermissions("B", "usr:1");
        await cache.SetAsync(legacy, "old-allow", cancellationToken: Token);
        await cache.SetAsync(home, "allow-A", tags: [CacheKeys.Tags.Permissions], cancellationToken: Token);
        Assert.Equal("deny-B", await ReadAsync(cache, alternate, "deny-B"));
        Assert.Equal("deny-other", await ReadAsync(other.GetRequiredService<HybridCache>(), home, "deny-other"));

        await cache.RemoveAsync([home, legacy], Token);
        Assert.Equal("revoked", await ReadAsync(cache, home, "revoked"));
        Assert.Equal("unused", await ReadAsync(cache, legacy, "unused"));
        Assert.Equal("deny-B", await ReadAsync(cache, alternate, "unexpected"));
    }

    [Fact]
    public async Task ParallelMissesJoinOneLoadAndLaterHitsAvoidTheFactory()
    {
        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        ValueTask<string> LoadAsync(CancellationToken token)
        {
            Interlocked.Increment(ref calls);
            return new ValueTask<string>(release.Task.WaitAsync(TimeSpan.FromSeconds(10), token));
        }

        var requests = Enumerable.Range(0, 24)
            .Select(_ => cache.GetOrCreateAsync("coalesce", LoadAsync, cancellationToken: Token).AsTask())
            .ToArray();
        release.SetResult("loaded");
        var values = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.All(values, static value => Assert.Equal("loaded", value));
        Assert.Equal("loaded", await ReadAsync(cache, "coalesce", "unexpected"));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task FailedOrCancelledLoadsRemainRetryableAndPreserveTheFailure()
    {
        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        var fault = new InvalidOperationException("synthetic load failure");
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await cache.GetOrCreateAsync("fault", _ => ValueTask.FromException<string>(fault), cancellationToken: Token).ConfigureAwait(true));
        Assert.Same(fault, actual);
        Assert.Equal("retry", await ReadAsync(cache, "fault", "retry"));

        var cancelled = new CancellationToken(canceled: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await cache.GetOrCreateAsync("cancel", _ => ValueTask.FromCanceled<string>(cancelled), cancellationToken: Token).ConfigureAwait(true));
        Assert.Equal("retried", await ReadAsync(cache, "cancel", "retried"));

        Func<int, CancellationToken, ValueTask<string>> missing = null!;
        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await cache.GetOrCreateAsync("null", 0, missing, cancellationToken: Token).ConfigureAwait(true));
    }

    [Fact]
    public async Task NullConvenienceFactoriesAreRejectedBeforeHitsWhileNullStateIsAllowed()
    {
        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        await cache.SetAsync("hit", 1, cancellationToken: Token);

        Func<CancellationToken, ValueTask<int>> missing = null!;
        Func<HybridCacheEntryContext, CancellationToken, ValueTask<int>> missingContext = null!;
        await Assert.ThrowsAsync<ArgumentNullException>("factory", async () =>
            await cache.GetOrCreateAsync("hit", missing, cancellationToken: Token).ConfigureAwait(true));
        await Assert.ThrowsAsync<ArgumentNullException>("factory", async () =>
            await cache.GetOrCreateAsync("miss", missingContext, cancellationToken: Token).ConfigureAwait(true));
        Assert.Equal(6, await cache.GetOrCreateAsync("empty", missing,
            static (state, _) => ValueTask.FromResult(state is null ? 6 : 7), cancellationToken: Token));
    }

    [Fact]
    public async Task LocalExpirationAndPerRequestFlagsOverrideDefaults()
    {
        using var config = new ConfigurationManager();
        var clock = new ManualClock();
        using var host = new ServiceCollection()
            .AddSingleton<TimeProvider>(clock)
            .Configure<MemoryCacheOptions>(options => options.Clock = clock)
            .AddGhaylCaching(config)
            .BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        var settings = new HybridCacheEntryOptions
        {
            LocalCacheExpiration = TimeSpan.FromSeconds(2),
            Flags = HybridCacheEntryFlags.DisableDistributedCache
        };
        await cache.SetAsync("short", "original", settings, cancellationToken: Token);
        Assert.Equal("original", await ReadAsync(cache, "short", "wrong"));
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal("next", await ReadAsync(cache, "short", "next"));

        var bypass = new HybridCacheEntryOptions
        {
            Flags = HybridCacheEntryFlags.DisableLocalCache | HybridCacheEntryFlags.DisableDistributedCache
        };
        Assert.Equal("temporary", await cache.GetOrCreateAsync("short",
            static _ => ValueTask.FromResult("temporary"), bypass, cancellationToken: Token));
        Assert.Equal("next", await ReadAsync(cache, "short", "wrong"));
    }

    [Fact]
    public async Task FactoryContextCanPreventWritingItsResult()
    {
        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        var value = await cache.GetOrCreateAsync("context".AsSpan(), "once",
            static (state, context, _) =>
            {
                context.Flags = HybridCacheEntryFlags.DisableLocalCacheWrite | HybridCacheEntryFlags.DisableDistributedCacheWrite;
                return ValueTask.FromResult(state);
            }, cancellationToken: Token);

        Assert.Equal("once", value);
        Assert.Equal("fresh", await cache.GetOrCreateAsync("fresh", "fresh",
            static (state, _, _) => ValueTask.FromResult(state), cancellationToken: Token));
        Assert.Equal("later", await ReadAsync(cache, "context", "later"));
        Assert.Equal("later", await cache.GetOrCreateAsync("context".AsSpan(), "wrong",
            static (state, _) => ValueTask.FromResult(state), cancellationToken: Token));
    }

    [Fact]
    public async Task DistinctHostsReuseDistributedBytesAndKeepTheirOwnLocalCopies()
    {
        using var config = new ConfigurationManager();
        var shared = new SharedByteStore(Options.Create(new MemoryDistributedCacheOptions()));
        var services = new ServiceCollection().AddSingleton<IDistributedCache>(shared).AddGhaylCaching(config);
        using var writerHost = services.BuildServiceProvider();
        using var readerHost = services.BuildServiceProvider();
        var writer = writerHost.GetRequiredService<HybridCache>();
        var reader = readerHost.GetRequiredService<HybridCache>();
        await writer.SetAsync("shared", "stored", cancellationToken: Token);
        Assert.NotNull(await shared.GetAsync("shared", Token));
        Assert.Equal("stored", await ReadAsync(reader, "shared", "wrong"));

        await writer.RemoveAsync("shared", Token);
        Assert.Null(await shared.GetAsync("shared", Token));
        Assert.Equal("stored", await ReadAsync(reader, "shared", "wrong"));

        await writer.SetAsync("tagged", "old", tags: ["scope"], cancellationToken: Token);
        await writer.RemoveByTagAsync("scope", Token);
        using var newHost = services.BuildServiceProvider();
        var newReader = newHost.GetRequiredService<HybridCache>();
        Assert.Equal("fresh", await ReadAsync(newReader, "shared", "fresh"));
        Assert.Equal("changed", await ReadAsync(newReader, "tagged", "changed"));
    }

    [Fact]
    public async Task ImmutableReferenceIsReusedByTheNativeLocalCache()
    {
        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        var expected = new ImmutableSample("value");
        await cache.SetAsync("immutable", expected, cancellationToken: Token);
        var result = await cache.GetOrCreateAsync("immutable",
            static _ => ValueTask.FromResult(new ImmutableSample("wrong")), cancellationToken: Token);
        Assert.Same(expected, result);
    }

    [Fact]
    public async Task BulkInvalidationPreservesEntriesOutsideTheTags()
    {
        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        foreach (var tenant in new[] { "A", "B", "C" })
        {
            await cache.SetAsync(CacheKeys.TenantTheme(tenant), "original",
                tags: [CacheKeys.Tags.Tenant(tenant), CacheKeys.Tags.Themes], cancellationToken: Token);
        }

        await cache.RemoveByTagAsync([CacheKeys.Tags.Tenant("A"), CacheKeys.Tags.Tenant("C")], Token);
        Assert.Equal("changed", await ReadAsync(cache, CacheKeys.TenantTheme("A"), "changed"));
        Assert.Equal("original", await ReadAsync(cache, CacheKeys.TenantTheme("B"), "changed"));
        Assert.Equal("changed", await ReadAsync(cache, CacheKeys.TenantTheme("C"), "changed"));
    }

    private static ValueTask<string> ReadAsync(HybridCache cache, string key, string fallback)
        => cache.GetOrCreateAsync(key, fallback, static (value, _) => ValueTask.FromResult(value), cancellationToken: Token);

    [ImmutableObject(true)]
    private sealed record ImmutableSample(string Value);

    // HybridCache normally avoids duplicating its own in-process memory layer.
    // A distinct concrete store lets independent hosts exchange the actual encoded payload.
    private sealed class SharedByteStore(IOptions<MemoryDistributedCacheOptions> options) : MemoryDistributedCache(options);

    private sealed class ManualClock : TimeProvider, ISystemClock
    {
        public DateTimeOffset UtcNow { get; private set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => UtcNow;

        public void Advance(TimeSpan elapsed) => UtcNow += elapsed;
    }
}
