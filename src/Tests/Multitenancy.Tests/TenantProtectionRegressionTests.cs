using System.Collections.Concurrent;
using FluentValidation;
using GhaylStack.Framework.Caching;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.v1.ChangeTenantActivation;
using GhaylStack.Modules.Multitenancy.Services;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Multitenancy.Tests;

public sealed class TenantProtectionRegressionTests
{
    [Fact]
    public async Task ActivationRequiresExactlyOneScopedValidatorForTheTenantIdentifier()
    {
        var host = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        new MultitenancyModule().ConfigureServices(host);
        await using var services = host.Services.BuildServiceProvider(validateScopes: true);
        await using var first = services.CreateAsyncScope();
        await using var second = services.CreateAsyncScope();
        var validator = Assert.Single(first.ServiceProvider.GetServices<IValidator<ChangeTenantActivationCommand>>());
        Assert.Same(validator, first.ServiceProvider.GetRequiredService<IValidator<ChangeTenantActivationCommand>>());
        Assert.NotSame(validator, second.ServiceProvider.GetRequiredService<IValidator<ChangeTenantActivationCommand>>());

        var ct = TestContext.Current.CancellationToken;
        var invalid = await validator.ValidateAsync(new ChangeTenantActivationCommand(" \t", true), ct);
        Assert.Equal("TenantId", Assert.Single(invalid.Errors).PropertyName);
        var valid = await validator.ValidateAsync(new ChangeTenantActivationCommand("alpha", false), ct);
        Assert.True(valid.IsValid);
    }

    [Fact]
    public void InvalidReplacementDoesNotDestroyThePendingHandoff()
    {
        var host = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        new MultitenancyModule().ConfigureServices(host);
        using var provider = host.Services.BuildServiceProvider();
        var buffer = provider.GetRequiredService<ITenantInitialPasswordBuffer>();
        var original = "  " + Guid.NewGuid().ToString("N") + " تجربة  ";
        var other = Guid.NewGuid().ToString("N");

        buffer.Store("alpha", original);
        buffer.Store("beta", other);
        Assert.Throws<ArgumentException>(() => buffer.Store("ALPHA", "  "));
        Assert.Throws<ArgumentException>(() => buffer.Store(" ", other));
        Assert.Throws<ArgumentNullException>(() => buffer.Store("alpha", null!));
        Assert.Throws<ArgumentNullException>(() => buffer.Store(null!, other));
        Assert.Equal(other, buffer.TryConsume("BETA"));
        Assert.Equal(original, buffer.TryConsume("AlPhA"));
        Assert.Null(buffer.TryConsume("alpha"));
        Assert.Null(buffer.TryConsume("beta"));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task AnInterruptedRemovalStillInvalidatesTheOtherEntries(int blocked, bool deferred)
    {
        using var provider = CreateCacheProvider();
        var storage = provider.GetRequiredService<HybridCache>();
        var ct = TestContext.Current.CancellationToken;
        var keys = new[] { CacheKeys.TenantTheme("alpha"), CacheKeys.Tags.Tenant("alpha"), CacheKeys.DefaultTheme };
        var other = CacheKeys.TenantTheme("beta");
        await storage.SetAsync(keys[0], "previous", tags: [keys[1], CacheKeys.Tags.Themes], cancellationToken: ct);
        await storage.SetAsync(other, "unrelated", tags: [CacheKeys.Tags.Tenant("beta"), CacheKeys.Tags.Themes],
            cancellationToken: ct);
        await storage.SetAsync(keys[2], "default", cancellationToken: ct);
        var observed = new RemovalFaultCache(storage, deferred, keys[blocked]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(observed).InvalidateCacheAsync("alpha", ct));

        Assert.Equal(keys.Order(StringComparer.Ordinal), observed.Attempts.Order(StringComparer.Ordinal));
        Assert.Equal("unrelated", await ReadAsync(storage, other, ct));
        Assert.Equal("missing", await ReadAsync(storage, keys[0], ct));
        Assert.Equal(blocked == 2 ? "default" : "missing", await ReadAsync(storage, keys[2], ct));
    }

    [Fact]
    public async Task MultipleIndependentFailuresAreReportedTogether()
    {
        using var provider = CreateCacheProvider();
        var cache = new RemovalFaultCache(provider.GetRequiredService<HybridCache>(), false,
            CacheKeys.TenantTheme("alpha"), CacheKeys.Tags.Tenant("alpha"));
        var error = await Assert.ThrowsAsync<AggregateException>(() =>
            Service(cache).InvalidateCacheAsync("alpha", TestContext.Current.CancellationToken));

        Assert.Equal(2, error.InnerExceptions.Count);
        Assert.Contains(CacheKeys.DefaultTheme, cache.Attempts);
    }

    private static TenantThemeService Service(HybridCache cache)
        => new(cache, null!, null!, null!, NullLogger<TenantThemeService>.Instance, null!);

    private static ServiceProvider CreateCacheProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHybridCache();
        return services.BuildServiceProvider();
    }

    private static ValueTask<string> ReadAsync(HybridCache cache, string key, CancellationToken ct)
        => cache.GetOrCreateAsync(key, static _ => ValueTask.FromResult("missing"), cancellationToken: ct);

    // Successful operations go to the real HybridCache. The selected removal
    // fails either before it returns a ValueTask or on an async continuation.
    private sealed class RemovalFaultCache(HybridCache inner, bool deferred, params string[] failures) : HybridCache
    {
        public ConcurrentQueue<string> Attempts { get; } = new();

        public override ValueTask<T> GetOrCreateAsync<TState, T>(string key, TState state,
            Func<TState, CancellationToken, ValueTask<T>> factory, HybridCacheEntryOptions? options = null,
            IEnumerable<string>? tags = null, CancellationToken cancellationToken = default)
            => inner.GetOrCreateAsync(key, state, factory, options, tags, cancellationToken);

        public override ValueTask SetAsync<T>(string key, T value, HybridCacheEntryOptions? options = null,
            IEnumerable<string>? tags = null, CancellationToken cancellationToken = default)
            => inner.SetAsync(key, value, options, tags, cancellationToken);

        public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default)
            => Attempt(key, () => inner.RemoveAsync(key, cancellationToken));

        public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default)
            => Attempt(tag, () => inner.RemoveByTagAsync(tag, cancellationToken));

        private ValueTask Attempt(string name, Func<ValueTask> remove)
        {
            Attempts.Enqueue(name);
            if (!failures.Contains(name, StringComparer.Ordinal))
            {
                return remove();
            }

            return deferred ? FailLaterAsync() : throw new InvalidOperationException("Removal interrupted.");
        }

        private static async ValueTask FailLaterAsync()
        {
            await Task.Yield();
            throw new InvalidOperationException("Removal interrupted.");
        }
    }
}
