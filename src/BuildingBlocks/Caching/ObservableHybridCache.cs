using System.Diagnostics;
using GhaylStack.Framework.Caching.Telemetry;
using Microsoft.Extensions.Caching.Hybrid;

namespace GhaylStack.Framework.Caching;

internal sealed class ObservableHybridCache(HybridCache inner) : HybridCache
{
    public override ValueTask<T> GetOrCreateAsync<TState, T>(
        string key,
        TState state,
        Func<TState, CancellationToken, ValueTask<T>> factory,
        HybridCacheEntryOptions? options = null,
        IEnumerable<string>? tags = null,
        CancellationToken cancellationToken = default)
    {
        ValidateFactory<TState, Func<CancellationToken, ValueTask<T>>>(state, factory);
        return CachingTelemetry.ObserveReads
            ? ReadObservedAsync(key, state, factory, null, options, tags, cancellationToken)
            : inner.GetOrCreateAsync(key, state, factory, options, tags, cancellationToken);
    }

    public override ValueTask<T> GetOrCreateAsync<TState, T>(
        string key,
        TState state,
        Func<TState, HybridCacheEntryContext, CancellationToken, ValueTask<T>> factory,
        HybridCacheEntryOptions? options = null,
        IEnumerable<string>? tags = null,
        CancellationToken cancellationToken = default)
    {
        ValidateFactory<TState, Func<HybridCacheEntryContext, CancellationToken, ValueTask<T>>>(state, factory);
        return CachingTelemetry.ObserveReads
            ? ReadObservedAsync(key, state, null, factory, options, tags, cancellationToken)
            : inner.GetOrCreateAsync(key, state, factory, options, tags, cancellationToken);
    }

    public override ValueTask<T> GetOrCreateAsync<TState, T>(
        ReadOnlySpan<char> key,
        TState state,
        Func<TState, CancellationToken, ValueTask<T>> factory,
        HybridCacheEntryOptions? options = null,
        IEnumerable<string>? tags = null,
        CancellationToken cancellationToken = default)
    {
        ValidateFactory<TState, Func<CancellationToken, ValueTask<T>>>(state, factory);
        return CachingTelemetry.ObserveReads
            ? ReadObservedAsync(key.ToString(), state, factory, null, options, tags, cancellationToken)
            : inner.GetOrCreateAsync(key, state, factory, options, tags, cancellationToken);
    }

    public override ValueTask<T> GetOrCreateAsync<TState, T>(
        ReadOnlySpan<char> key,
        TState state,
        Func<TState, HybridCacheEntryContext, CancellationToken, ValueTask<T>> factory,
        HybridCacheEntryOptions? options = null,
        IEnumerable<string>? tags = null,
        CancellationToken cancellationToken = default)
    {
        ValidateFactory<TState, Func<HybridCacheEntryContext, CancellationToken, ValueTask<T>>>(state, factory);
        return CachingTelemetry.ObserveReads
            ? ReadObservedAsync(key.ToString(), state, null, factory, options, tags, cancellationToken)
            : inner.GetOrCreateAsync(key, state, factory, options, tags, cancellationToken);
    }

    public override async ValueTask SetAsync<T>(
        string key,
        T value,
        HybridCacheEntryOptions? options = null,
        IEnumerable<string>? tags = null,
        CancellationToken cancellationToken = default)
    {
        using var activity = CachingTelemetry.Start("cache.set", key);
        try
        {
            await inner.SetAsync(key, value, options, tags, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            throw;
        }
    }

    public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default)
        => InvalidateAsync(key, false, cancellationToken);

    public override ValueTask RemoveAsync(IEnumerable<string> keys, CancellationToken cancellationToken = default)
    {
        CachingTelemetry.Invalidations.Add(1);
        return inner.RemoveAsync(keys, cancellationToken);
    }

    public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default)
        => InvalidateAsync(tag, true, cancellationToken);

    public override ValueTask RemoveByTagAsync(IEnumerable<string> tags, CancellationToken cancellationToken = default)
    {
        CachingTelemetry.Invalidations.Add(1);
        return inner.RemoveByTagAsync(tags, cancellationToken);
    }

    private static void ValidateFactory<TState, TCallback>(TState state, Delegate factory)
        where TCallback : Delegate
    {
        ArgumentNullException.ThrowIfNull(factory);

        // HybridCache's convenience overloads pass the user's callback as state and a
        // framework adapter as factory. A caller's own state may legitimately be null.
        if (typeof(TState) == typeof(TCallback) && state is null && factory.Method.Module == typeof(HybridCache).Module)
        {
            throw new ArgumentNullException(nameof(factory));
        }
    }

    private async ValueTask InvalidateAsync(string address, bool isTag, CancellationToken cancellationToken)
    {
        CachingTelemetry.Invalidations.Add(1);
        using var activity = CachingTelemetry.Start(isTag ? "cache.remove_by_tag" : "cache.remove", address, isTag);
        try
        {
            var pending = isTag
                ? inner.RemoveByTagAsync(address, cancellationToken)
                : inner.RemoveAsync(address, cancellationToken);
            await pending.ConfigureAwait(false);
        }
        catch
        {
            activity?.SetStatus(ActivityStatusCode.Error);
            throw;
        }
    }

    // Keep all captured state off the unobserved path. Preserve TState even as listeners
    // come and go, so concurrent requests can join the same in-flight operation.
    private async ValueTask<T> ReadObservedAsync<TState, T>(
        string key,
        TState state,
        Func<TState, CancellationToken, ValueTask<T>>? factory,
        Func<TState, HybridCacheEntryContext, CancellationToken, ValueTask<T>>? contextualFactory,
        HybridCacheEntryOptions? options,
        IEnumerable<string>? tags,
        CancellationToken cancellationToken)
    {
        using var activity = CachingTelemetry.Start("cache.get_or_create", key);
        var invoked = false;
        try
        {
            var pending = factory is null
                ? inner.GetOrCreateAsync<TState, T>(key, state, LoadAsync, options, tags, cancellationToken)
                : inner.GetOrCreateAsync<TState, T>(key, state, LoadWithoutContextAsync, options, tags, cancellationToken);
            var result = await pending.ConfigureAwait(false);

            (invoked ? CachingTelemetry.Misses : CachingTelemetry.Hits).Add(1);
            if (activity?.IsAllDataRequested == true)
            {
                activity.SetTag("cache.hit", !invoked);
            }

            return result;
        }
        catch
        {
            // Exceptions may contain addresses or values. Publish only the outcome.
            activity?.SetStatus(ActivityStatusCode.Error);
            throw;
        }

        ValueTask<T> LoadWithoutContextAsync(TState input, CancellationToken token)
            => LoadAsync(input, null, token);

        async ValueTask<T> LoadAsync(TState input, HybridCacheEntryContext? context, CancellationToken token)
        {
            invoked = true;
            var start = Stopwatch.GetTimestamp();
            try
            {
                var value = factory is null
                    ? contextualFactory!(input, context!, token)
                    : factory(input, token);
                return await value.ConfigureAwait(false);
            }
            finally
            {
                CachingTelemetry.FactoryDuration.Record(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        }
    }
}
