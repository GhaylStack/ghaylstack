using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using GhaylStack.Framework.Caching.Telemetry;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GhaylStack.Framework.Caching.Tests.Independent;

// Meter and activity listeners see all hosts in this process.
[CollectionDefinition(nameof(CacheObservationTests), DisableParallelization = true)]
[Collection(nameof(CacheObservationTests))]
public sealed class CacheObservationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("ghayl.cache.hits", "{hit}", 1)]
    [InlineData("ghayl.cache.misses", "{miss}", 1)]
    [InlineData("ghayl.cache.invalidations", "{invalidation}", 4)]
    public async Task ACounterCanBeTheOnlyListener(string name, string unit, int expected)
    {
        var samples = new ConcurrentQueue<(Instrument Instrument, long Value, int TagCount)>();
        using var listener = CreateMeterListener(name);
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            samples.Enqueue((instrument, value, tags.Length)));
        listener.Start();

        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        Assert.Equal(5, await ReadAsync(cache, "entry", 5));
        Assert.Equal(5, await ReadAsync(cache, "entry", 6));
        await ExpectFaultAsync(cache);
        await cache.RemoveAsync("entry", Token);
        await cache.RemoveByTagAsync("tag", Token);
        await cache.RemoveAsync(["one", "two"], Token);
        await cache.RemoveByTagAsync(["first", "second"], Token);

        Assert.Equal(expected, samples.Sum(static sample => sample.Value));
        Assert.All(samples, sample =>
        {
            Assert.IsType<Counter<long>>(sample.Instrument);
            Assert.Equal(unit, sample.Instrument.Unit);
            Assert.Equal(1, sample.Value);
            Assert.Equal(0, sample.TagCount);
        });
    }

    [Fact]
    public async Task DurationAloneObservesSuccessfulAndFailedFactoriesButSkipsHits()
    {
        var samples = new ConcurrentQueue<(Instrument Instrument, double Value, int TagCount)>();
        using var listener = CreateMeterListener("ghayl.cache.factory.duration");
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            samples.Enqueue((instrument, value, tags.Length)));
        listener.Start();
        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        await ReadAsync(cache, "same", 1);
        await ReadAsync(cache, "same", 2);
        await ExpectFaultAsync(cache);

        Assert.Collection(samples, VerifyTiming, VerifyTiming);

        static void VerifyTiming((Instrument Instrument, double Value, int TagCount) sample)
        {
            Assert.IsType<Histogram<double>>(sample.Instrument);
            Assert.Equal("ms", sample.Instrument.Unit);
            Assert.True(double.IsFinite(sample.Value) && sample.Value >= 0);
            Assert.Equal(0, sample.TagCount);
        }
    }

    [Fact]
    public async Task TracesOnlyPublishLengthsOutcomesAndSystemName()
    {
        const string key = "private:identity";
        const string tag = "private:tenant";
        var spans = new ConcurrentQueue<Activity>();
        using var listener = ListenToCache(spans);
        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        await cache.SetAsync(key, 9, tags: [tag], cancellationToken: Token);
        Assert.Equal(9, await ReadAsync(cache, key, 10));
        await cache.RemoveByTagAsync(tag, Token);
        Assert.Equal(10, await ReadAsync(cache, key, 10));
        await cache.RemoveAsync(key, Token);
        await ExpectFaultAsync(cache);

        Assert.Collection(spans,
            span => CheckSpan(span, "cache.set", key.Length),
            span => CheckSpan(span, "cache.get_or_create", key.Length, hit: true),
            span => CheckSpan(span, "cache.remove_by_tag", tag.Length),
            span => CheckSpan(span, "cache.get_or_create", key.Length, hit: false),
            span => CheckSpan(span, "cache.remove", key.Length),
            span => CheckSpan(span, "cache.get_or_create", "failure".Length, failed: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedMutationsKeepErrorsPrivateAndCountTheInvalidation(bool tracing)
    {
        var spans = new ConcurrentQueue<Activity>();
        using var activityListener = tracing ? ListenToCache(spans) : null;
        var attempts = 0L;
        using var meterListener = CreateMeterListener("ghayl.cache.invalidations");
        meterListener.SetMeasurementEventCallback<long>((_, value, _, _) => Interlocked.Add(ref attempts, value));
        meterListener.Start();

        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        await Assert.ThrowsAnyAsync<ArgumentException>(async () =>
            await cache.SetAsync("invalid", 1, tags: [""], cancellationToken: Token).ConfigureAwait(true));
        host.GetRequiredService<IMemoryCache>().Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await cache.RemoveAsync("gone", Token).ConfigureAwait(true));

        Assert.Equal(1, attempts);
        if (!tracing)
        {
            Assert.Empty(spans);
            return;
        }

        Assert.Collection(spans,
            span => CheckSpan(span, "cache.set", 7, failed: true),
            span => CheckSpan(span, "cache.remove", 4, failed: true));
    }

    [Fact]
    public async Task PropagationOnlySamplingDoesNotRecordReadTags()
    {
        var spans = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == CachingTelemetry.ActivitySourceName,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.PropagationData,
            ActivityStopped = spans.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        Assert.Equal(2, await ReadAsync(cache, "unrecorded", 2));
        Assert.Empty(Assert.Single(spans).TagObjects);
    }

    [Fact]
    public async Task OneCoalescedReaderMissesAndTheRestAreHits()
    {
        var spans = new ConcurrentQueue<Activity>();
        using var listener = ListenToCache(spans);
        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = Enumerable.Range(0, 12).Select(_ =>
            cache.GetOrCreateAsync("shared", gate, static (state, token) =>
                new ValueTask<int>(state.Task.WaitAsync(TimeSpan.FromSeconds(10), token)), cancellationToken: Token)
                .AsTask()).ToArray();

        gate.SetResult(11);
        Assert.All(await Task.WhenAll(reads).WaitAsync(TimeSpan.FromSeconds(10), Token), static value => Assert.Equal(11, value));
        Assert.Single(spans, static span => span.GetTagItem("cache.hit") is false);
        Assert.Equal(11, spans.Count(static span => span.GetTagItem("cache.hit") is true));
    }

    [Fact]
    public async Task CancellingOneWaiterKeepsTheSharedLoaderAlive()
    {
        var spans = new ConcurrentQueue<Activity>();
        using var listener = ListenToCache(spans);
        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        static ValueTask<int> Load(TaskCompletionSource<int> gate, CancellationToken token)
            => new(gate.Task.WaitAsync(TimeSpan.FromSeconds(10), token));

        Task<int> JoinAsync(CancellationToken token)
            => cache.GetOrCreateAsync("work", release, Load, cancellationToken: token).AsTask();

        var winner = JoinAsync(Token);
        var waiter = JoinAsync(caller.Token);
        try
        {
            await caller.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter.WaitAsync(TimeSpan.FromSeconds(5), Token));
        }
        finally
        {
            release.TrySetResult(17);
        }

        Assert.Equal(17, await winner.WaitAsync(TimeSpan.FromSeconds(5), Token));
        Assert.Equal(17, await ReadAsync(cache, "work", 99));
        Assert.Collection(spans,
            span => CheckSpan(span, "cache.get_or_create", 4, failed: true),
            span => CheckSpan(span, "cache.get_or_create", 4, hit: false),
            span => CheckSpan(span, "cache.get_or_create", 4, hit: true));
    }

    [Fact]
    public async Task ContextAndSpanOverloadsKeepFactoryWritePolicyWhenObserved()
    {
        var spans = new ConcurrentQueue<Activity>();
        using var listener = ListenToCache(spans);
        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();

        static ValueTask<int> Load(int input, HybridCacheEntryContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            context.Flags = HybridCacheEntryFlags.DisableLocalCacheWrite | HybridCacheEntryFlags.DisableDistributedCacheWrite;
            return ValueTask.FromResult(input);
        }

        Assert.Equal(1, await cache.GetOrCreateAsync("ctx", 1, Load, cancellationToken: Token));
        Assert.Equal(2, await cache.GetOrCreateAsync("ctx".AsSpan(), 2, Load, cancellationToken: Token));
        Assert.Equal(3, await cache.GetOrCreateAsync("ctx".AsSpan(), 3,
            static (value, _) => ValueTask.FromResult(value), cancellationToken: Token));
        Assert.Collection(spans, CheckMiss, CheckMiss, CheckMiss);
        static void CheckMiss(Activity span) => CheckSpan(span, "cache.get_or_create", 3, hit: false);
    }

    [Fact]
    public async Task ListenerFreeWarmHitsAvoidAllocatingPerRequest()
    {
        using var config = new ConfigurationManager();
        using var host = new ServiceCollection().AddGhaylCaching(config).BuildServiceProvider();
        var cache = host.GetRequiredService<HybridCache>();
        var baselineServices = new ServiceCollection().AddDistributedMemoryCache();
        baselineServices.AddHybridCache();
        using var baselineHost = baselineServices.BuildServiceProvider();
        var baseline = baselineHost.GetRequiredService<HybridCache>();
        await ReadAsync(baseline, "hot", 1);
        await ReadAsync(cache, "hot", 1);
        await WarmReadsAsync(baseline);
        await WarmReadsAsync(cache);

        // Tiered compilation can change allocations inside the native cache. Compare the
        // same request shape on this runtime and allow only fixed measurement overhead.
        var nativeBytes = await WarmReadsAsync(baseline);
        var observedBytes = await WarmReadsAsync(cache);
        Assert.InRange(observedBytes, 0, nativeBytes + 4096);
    }

    private static async ValueTask<long> WarmReadsAsync(HybridCache cache)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var total = 0;
        for (int i = 0; i < 2048; i++)
        {
            total += await cache.GetOrCreateAsync("hot", 0, static (value, _) => ValueTask.FromResult(value),
                cancellationToken: CancellationToken.None).ConfigureAwait(false);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(2048, total);
        return allocated;
    }

    private static void CheckSpan(Activity span, string operation, int length, bool? hit = null, bool failed = false)
    {
        Assert.Equal("Ghayl.Caching", span.Source.Name);
        Assert.Equal(ActivityKind.Internal, span.Kind);
        Assert.Equal(operation, span.OperationName);
        Assert.Equal(operation, span.DisplayName);
        Assert.Equal(failed ? ActivityStatusCode.Error : ActivityStatusCode.Unset, span.Status);
        Assert.Null(span.StatusDescription);
        Assert.Empty(span.Events);
        Assert.Equal("ghayl.hybrid", span.GetTagItem("cache.system"));
        var lengthTag = operation == "cache.remove_by_tag" ? "cache.tag.length" : "cache.key.length";
        Assert.Equal(length, span.GetTagItem(lengthTag));
        Assert.Equal(hit, span.GetTagItem("cache.hit"));
        Assert.All(span.TagObjects, item => Assert.Contains(item.Key, new[] { "cache.system", lengthTag, "cache.hit" }));
    }

    private static ActivityListener ListenToCache(ConcurrentQueue<Activity> spans)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name == CachingTelemetry.ActivitySourceName,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = spans.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static MeterListener CreateMeterListener(string name) => new()
    {
        InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "Ghayl.Caching" && instrument.Name == name)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        }
    };

    private static ValueTask<int> ReadAsync(HybridCache cache, string key, int value)
        => cache.GetOrCreateAsync(key, value, static (state, _) => ValueTask.FromResult(state), cancellationToken: Token);

    private static Task<InvalidOperationException> ExpectFaultAsync(HybridCache cache)
    {
        var failure = new InvalidOperationException("private failure details");
        return Assert.ThrowsAsync<InvalidOperationException>(() =>
            cache.GetOrCreateAsync("failure", _ => ValueTask.FromException<int>(failure), cancellationToken: Token).AsTask());
    }
}
