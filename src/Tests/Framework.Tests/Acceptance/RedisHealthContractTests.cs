using System.Collections.Concurrent;
using GhaylStack.Framework.Web.Health;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Framework.Tests.Acceptance;

public sealed class RedisHealthContractTests
{
    private const string ProbeKey = "__health_check__";
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task A_successful_probe_writes_then_removes_only_the_short_lived_marker()
    {
        using var cache = new RecordingCache();
        using var caller = new CancellationTokenSource();
        await cache.Store.SetStringAsync("unrelated", "keep", caller.Token);
        var check = new RedisHealthCheck(cache: cache);

        var result = await check.CheckHealthAsync(context: new HealthCheckContext(), cancellationToken: caller.Token);

        AssertHealthy(result);
        AssertProbe(cache, caller.Token);
        Assert.Null(await cache.Store.GetAsync(ProbeKey, caller.Token));
        Assert.Equal("keep", await cache.Store.GetStringAsync("unrelated", caller.Token));
    }

    [Fact]
    public async Task A_synchronous_write_exception_stops_the_probe_before_removal()
    {
        var failure = new InvalidOperationException("Write rejected.");
        using var cache = new RecordingCache { OnWrite = _ => throw failure };

        var result = await new RedisHealthCheck(cache).CheckHealthAsync(new HealthCheckContext());

        AssertFailure(result, failure);
        AssertWrite(Assert.Single(cache.Calls), CancellationToken.None);
    }

    [Fact]
    public async Task A_pending_write_must_succeed_before_removal_can_start()
    {
        using var caller = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var write = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new IOException("Write failed.");
        using var cache = new RecordingCache
        {
            OnWrite = _ =>
            {
                entered.TrySetResult();
                return write.Task;
            }
        };

        var probe = new RedisHealthCheck(cache).CheckHealthAsync(new HealthCheckContext(), caller.Token);
        try
        {
            await entered.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);
            Assert.False(probe.IsCompleted);
            AssertWrite(Assert.Single(cache.Calls), caller.Token);
        }
        finally
        {
            write.TrySetException(failure);
        }

        AssertFailure(await probe, failure);
        AssertWrite(Assert.Single(cache.Calls), caller.Token);
    }

    [Fact]
    public async Task A_failed_removal_keeps_the_provider_exception_and_prevents_success()
    {
        using var caller = new CancellationTokenSource();
        var failure = new IOException("Removal failed.");
        using var cache = new RecordingCache { OnRemove = _ => Task.FromException(failure) };

        var result = await new RedisHealthCheck(cache).CheckHealthAsync(new HealthCheckContext(), caller.Token);

        AssertFailure(result, failure);
        AssertProbe(cache, caller.Token);
        Assert.Equal("ok", await cache.Store.GetStringAsync(ProbeKey, caller.Token));
    }

    [Fact]
    public async Task A_pre_canceled_caller_reaches_the_provider_and_returns_an_unhealthy_result()
    {
        using var caller = new CancellationTokenSource();
        await caller.CancelAsync();
        using var cache = new RecordingCache { OnWrite = static token => Task.FromCanceled(token) };

        var result = await new RedisHealthCheck(cache).CheckHealthAsync(new HealthCheckContext(), caller.Token);

        var canceled = Assert.IsAssignableFrom<OperationCanceledException>(result.Exception);
        Assert.Equal(caller.Token, canceled.CancellationToken);
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal("Redis is not accessible.", result.Description);
        AssertWrite(Assert.Single(cache.Calls), caller.Token);
    }

    [Fact]
    public async Task Provider_cancellation_during_removal_preserves_the_exception_even_with_an_active_caller()
    {
        using var caller = new CancellationTokenSource();
        using var provider = new CancellationTokenSource();
        await provider.CancelAsync();
        var failure = new OperationCanceledException(provider.Token);
        using var cache = new RecordingCache { OnRemove = _ => Task.FromException(failure) };

        var result = await new RedisHealthCheck(cache).CheckHealthAsync(new HealthCheckContext(), caller.Token);

        AssertFailure(result, failure);
        Assert.False(caller.IsCancellationRequested);
        AssertProbe(cache, caller.Token);
    }

    [Fact]
    public async Task Overlapping_probes_share_the_marker_but_keep_independent_tokens_and_results()
    {
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var removal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failure = new IOException("First removal failed.");
        using var cache = new RecordingCache
        {
            OnRemove = token =>
            {
                entered.TrySetResult();
                return token == first.Token ? removal.Task : null;
            }
        };
        var check = new RedisHealthCheck(cache);

        var pending = check.CheckHealthAsync(new HealthCheckContext(), first.Token);
        try
        {
            await entered.Task.WaitAsync(Guard, TestContext.Current.CancellationToken);
            AssertProbe(cache, first.Token);
            var next = check.CheckHealthAsync(new HealthCheckContext(), second.Token);
            AssertHealthy(await next.WaitAsync(Guard, TestContext.Current.CancellationToken));
            Assert.False(pending.IsCompleted);
        }
        finally
        {
            removal.TrySetException(failure);
        }

        AssertFailure(await pending, failure);
        Assert.Collection(cache.Calls,
            call => AssertWrite(call, first.Token),
            call => AssertRemove(call, first.Token),
            call => AssertWrite(call, second.Token),
            call => AssertRemove(call, second.Token));
    }

    private static void AssertHealthy(HealthCheckResult result)
    {
        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Equal("Redis is accessible.", result.Description);
        Assert.Null(result.Exception);
    }

    private static void AssertFailure(HealthCheckResult result, Exception failure)
    {
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal("Redis is not accessible.", result.Description);
        Assert.Same(failure, result.Exception);
    }

    private static void AssertProbe(RecordingCache cache, CancellationToken token) =>
        Assert.Collection(cache.Calls, call => AssertWrite(call, token), call => AssertRemove(call, token));

    private static void AssertWrite(CacheCall call, CancellationToken token)
    {
        Assert.Equal(nameof(IDistributedCache.SetAsync), call.Operation);
        Assert.Equal(ProbeKey, call.Key);
        Assert.Equal(token, call.Token);
        Assert.Equal("ok"u8.ToArray(), call.Payload);
        Assert.Equal(TimeSpan.FromSeconds(5), call.Lifetime);
        Assert.Null(call.Absolute);
        Assert.Null(call.Sliding);
    }

    private static void AssertRemove(CacheCall call, CancellationToken token) =>
        Assert.Equal(new CacheCall(nameof(IDistributedCache.RemoveAsync), ProbeKey, token), call);

    private sealed record CacheCall(string Operation, string Key, CancellationToken Token)
    {
        public byte[]? Payload { get; init; }
        public TimeSpan? Lifetime { get; init; }
        public DateTimeOffset? Absolute { get; init; }
        public TimeSpan? Sliding { get; init; }
    }

    private sealed class RecordingCache : IDistributedCache, IDisposable
    {
        private readonly ServiceProvider _provider = new ServiceCollection().AddDistributedMemoryCache().BuildServiceProvider();

        public IDistributedCache Store => _provider.GetRequiredService<IDistributedCache>();
        public ConcurrentQueue<CacheCall> Calls { get; } = new();
        public Func<CancellationToken, Task>? OnWrite { get; init; }
        public Func<CancellationToken, Task?>? OnRemove { get; init; }

        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
        {
            Calls.Enqueue(new CacheCall(nameof(SetAsync), key, token)
            {
                Payload = [.. value],
                Lifetime = options.AbsoluteExpirationRelativeToNow,
                Absolute = options.AbsoluteExpiration,
                Sliding = options.SlidingExpiration
            });
            return OnWrite?.Invoke(token) ?? Store.SetAsync(key, value, options, token);
        }

        public Task RemoveAsync(string key, CancellationToken token = default)
        {
            Calls.Enqueue(new CacheCall(nameof(RemoveAsync), key, token));
            return OnRemove?.Invoke(token) ?? Store.RemoveAsync(key, token);
        }

        public byte[]? Get(string key) => throw Unexpected(nameof(Get), key);
        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => throw Unexpected(nameof(GetAsync), key, token);
        public void Refresh(string key) => throw Unexpected(nameof(Refresh), key);
        public Task RefreshAsync(string key, CancellationToken token = default) => throw Unexpected(nameof(RefreshAsync), key, token);
        public void Remove(string key) => throw Unexpected(nameof(Remove), key);
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw Unexpected(nameof(Set), key);
        public void Dispose() => _provider.Dispose();

        private InvalidOperationException Unexpected(string operation, string key, CancellationToken token = default)
        {
            Calls.Enqueue(new CacheCall(operation, key, token));
            return new InvalidOperationException($"Unexpected cache operation {operation}.");
        }
    }
}
