using System.Diagnostics;
using GhaylStack.Framework.Caching;
using GhaylStack.Modules.Identity.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using static GhaylStack.Modules.Identity.Tests.Authorization.PermissionReadScope;

namespace GhaylStack.Modules.Identity.Tests.Authorization;

public sealed class PermissionEvictionBoundaryTests
{
    private static string Selected => CacheKeys.UserPermissions(Tenant, Subject);
    private static string Unscoped => CacheKeys.UserPermissions(Subject);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_failed_removal_preserves_its_error_and_still_retires_the_other_entries(bool deferred)
    {
        await using var scope = new PermissionReadScope();
        scope.Http.User = Principal(Subject, "east");
        var home = CacheKeys.UserPermissions("east", Subject);
        var failure = new IOException("Selected partition unavailable.");
        var removals = new RemovalBoundary(scope.Cache);
        removals.Failures.Add(Selected, _ => deferred ? AfterYieldAsync(failure) : throw failure);
        var service = ActivatorUtilities.CreateInstance<UserPermissionService>(scope.Services, removals);
        foreach (var key in new[] { Selected, home, Unscoped })
        {
            await scope.Cache.SetAsync(key, "present", cancellationToken: Token);
        }

        using var trace = new Activity("Retire partitions");
        trace.Start();
        var error = await Assert.ThrowsAsync<IOException>(() => service.InvalidatePermissionCacheAsync(Subject, Token));
        Assert.Same(failure, error);
        removals.AssertTargets(Selected, home, Unscoped);
        Assert.Single(trace.Events, item => item.Name == "identity.permissions.cleanup.failed");
        Assert.Equal("present", await ReadCacheAsync(scope.Cache, Selected));
        Assert.Equal("absent", await ReadCacheAsync(scope.Cache, home));
        Assert.Equal("absent", await ReadCacheAsync(scope.Cache, Unscoped));
    }

    [Fact]
    public async Task An_ambiguous_subject_keeps_the_tag_cleanup_and_all_independent_failures()
    {
        await using var scope = new PermissionReadScope();
        scope.Http.User = Principal("other", Tenant);
        var keyFailure = new IOException("Key removal interrupted.");
        var tagFailure = new TimeoutException("Tag removal interrupted.");
        var removals = new RemovalBoundary(scope.Cache);
        removals.Failures.Add(Selected, _ => throw keyFailure);
        removals.Failures.Add(CacheKeys.Tags.Permissions, _ => AfterYieldAsync(tagFailure));
        var service = ActivatorUtilities.CreateInstance<UserPermissionService>(scope.Services, removals);
        await scope.Cache.SetAsync(Unscoped, "present", cancellationToken: Token);

        using var trace = new Activity("Retire ambiguous grants");
        trace.Start();
        var failure = await Assert.ThrowsAsync<AggregateException>(() => service.InvalidatePermissionCacheAsync(Subject, Token));
        Assert.Equal(2, failure.InnerExceptions.Count);
        Assert.Contains(keyFailure, failure.InnerExceptions);
        Assert.Contains(tagFailure, failure.InnerExceptions);
        removals.AssertTargets(Selected, Unscoped, CacheKeys.Tags.Permissions);
        Assert.Equal(CacheKeys.Tags.Permissions, Assert.Single(removals.Tags));
        Assert.Equal(2, trace.Events.Count(item => item.Name == "identity.permissions.cleanup.failed"));
        Assert.Equal("absent", await ReadCacheAsync(scope.Cache, Unscoped));
    }

    [Fact]
    public async Task A_cancelled_caller_takes_priority_over_an_in_progress_cache_error()
    {
        await using var scope = new PermissionReadScope();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var removals = new RemovalBoundary(scope.Cache);
        CancellationToken observed = default;
        async ValueTask Interrupt(CancellationToken token)
        {
            observed = token;
            await stop.CancelAsync();
            throw new IOException("Interrupted by the caller.");
        }

        removals.Failures.Add(Selected, Interrupt);
        removals.Failures.Add(Unscoped, Interrupt);
        var service = ActivatorUtilities.CreateInstance<UserPermissionService>(scope.Services, removals);
        var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.InvalidatePermissionCacheAsync(Subject, stop.Token));
        Assert.Equal(stop.Token, cancellation.CancellationToken);
        Assert.NotEqual(stop.Token, observed);
        Assert.True(observed.IsCancellationRequested);
        Assert.Single(removals.Attempts);
    }

    [Fact]
    public async Task Losing_both_evictions_cannot_restore_a_deleted_role_grant()
    {
        await using var scope = new PermissionReadScope();
        await scope.GrantAsync();
        var removals = new RemovalBoundary(scope.Cache);
        foreach (var key in new[] { Selected, Unscoped })
        {
            await scope.Cache.SetAsync<List<string>>(key, [Read], cancellationToken: Token);
            removals.Failures.Add(key, _ => ValueTask.FromException(new IOException("Still cached.")));
        }

        var service = ActivatorUtilities.CreateInstance<UserPermissionService>(scope.Services, removals);
        Assert.True(await service.HasPermissionAsync(Subject, Read, Token));
        scope.Database.RoleClaims.Remove(await scope.Database.RoleClaims.SingleAsync(Token));
        await scope.Database.SaveChangesAsync(Token);

        var errors = await Assert.ThrowsAsync<AggregateException>(() => service.InvalidatePermissionCacheAsync(Subject, Token));
        Assert.Equal(2, errors.InnerExceptions.Count);
        removals.AssertTargets(Selected, Unscoped);
        Assert.Empty(removals.Tags);
        foreach (var key in removals.Attempts)
        {
            var stale = await scope.Cache.GetOrCreateAsync<List<string>>(key,
                static _ => ValueTask.FromResult(new List<string>()), cancellationToken: Token);
            Assert.Equal(Read, Assert.Single(stale));
        }

        Assert.False(await service.HasPermissionAsync(Subject, Read, Token));
        var effective = await service.GetPermissionsAsync(Subject, Token);
        Assert.NotNull(effective);
        Assert.Empty(effective);
    }

    private static ValueTask<string> ReadCacheAsync(HybridCache cache, string key) =>
        cache.GetOrCreateAsync(key, static _ => ValueTask.FromResult("absent"), cancellationToken: Token);

    private static async ValueTask AfterYieldAsync(Exception fault)
    {
        await Task.Yield();
        throw fault;
    }

    // Successful removals reach the real cache. Permission reads must go to the database.
    private sealed class RemovalBoundary(HybridCache cache) : HybridCache
    {
        internal Dictionary<string, Func<CancellationToken, ValueTask>> Failures { get; } = new(StringComparer.Ordinal);
        internal List<string> Attempts { get; } = [];
        internal List<string> Tags { get; } = [];

        internal void AssertTargets(params string[] targets) =>
            Assert.Equal(targets.Order(StringComparer.Ordinal), Attempts.Order(StringComparer.Ordinal));

        public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) =>
            Dispatch(key, cache.RemoveAsync, cancellationToken);

        public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default)
        {
            Tags.Add(tag);
            return Dispatch(tag, cache.RemoveByTagAsync, cancellationToken);
        }

        private ValueTask Dispatch(string target, Func<string, CancellationToken, ValueTask> remove, CancellationToken token)
        {
            Attempts.Add(target);
            return Failures.TryGetValue(target, out var fail) ? fail(token) : remove(target, token);
        }

        public override ValueTask<T> GetOrCreateAsync<TState, T>(string key, TState state,
            Func<TState, CancellationToken, ValueTask<T>> factory, HybridCacheEntryOptions? options = null,
            IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("A cache read cannot decide permission.");

        public override ValueTask SetAsync<T>(string key, T value, HybridCacheEntryOptions? options = null,
            IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("An access check cannot repopulate retired grants.");
    }
}
