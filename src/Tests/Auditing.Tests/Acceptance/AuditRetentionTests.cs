using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Auditing.Tests.Acceptance;

public sealed class AuditRetentionTests
{
    private const string CatalogUnavailable = "The audit retention tenant list is unavailable.";
    private const string Incomplete = "Audit retention is incomplete. Retry the remaining work.";
    private const string ProviderDetail = "synthetic-catalog-detail";
    private const string FirstId = "synthetic-first-id";
    private const string SecondId = "synthetic-second-id";
    private const string FirstIdentifier = "synthetic-first-name";
    private const string SecondIdentifier = "synthetic-second-name";
    private const string PreviousId = "synthetic-previous-id";

    [Fact]
    public async Task DisabledRunIgnoresAnAlreadyCancelledTokenAndNeedsNoTenantServices()
    {
        using var run = new LocalRun(new AuditRetentionOptions { Enabled = false });
        await run.Job.RunAsync(new CancellationToken(canceled: true));
        run.AssertNoTenantServices();
    }

    [Fact]
    public async Task EnabledRunObservesCancellationBeforeAccessingTenantServices()
    {
        using var run = new LocalRun(Policy());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            run.Job.RunAsync(new CancellationToken(canceled: true)));
        run.AssertNoTenantServices();
    }

    [Fact]
    public async Task EmptyCatalogCompletesCleanly()
    {
        using var run = new LocalRun(Policy());
        await run.Job.RunAsync(TestContext.Current.CancellationToken);
        Assert.True(run.CatalogRequested);
        run.AssertNoTenantWork();
        Assert.Empty(run.Log.At(LogLevel.Error));
    }

    [Theory]
    [InlineData("activity", 0)]
    [InlineData("activity", -1)]
    [InlineData("entity", 0)]
    [InlineData("entity", -1)]
    [InlineData("security", 0)]
    [InlineData("security", -1)]
    [InlineData("exception", 0)]
    [InlineData("exception", -1)]
    [InlineData("batch", -1)]
    public async Task EachInvalidPolicyValueFailsBeforeTenantWork(string field, int value)
    {
        using var run = new LocalRun(Policy(field, value), TwoTenants);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => run.Job.RunAsync(TestContext.Current.CancellationToken));
        run.AssertNoTenantWork();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CatalogFailureCannotLeakDetailsOrBeginWorkOnAPartialList(bool deferred)
    {
        using var run = new LocalRun(Policy(), () => deferred
            ? Task.FromResult(PartialCatalog())
            : Task.FromException<IEnumerable<AppTenantInfo>>(new InvalidDataException(ProviderDetail)));
        await AssertSanitizedFailureAsync(run, CatalogUnavailable);
        run.AssertNoTenantWork();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CatalogCancellationWinsEvenWhenTheLookupReportsAnOrdinaryError(bool ordinaryError)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var run = new LocalRun(Policy(), () =>
        {
            stop.Cancel();
            return ordinaryError
                ? Task.FromException<IEnumerable<AppTenantInfo>>(new InvalidDataException(ProviderDetail))
                : Task.FromCanceled<IEnumerable<AppTenantInfo>>(stop.Token);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.Job.RunAsync(stop.Token));
        Assert.True(stop.IsCancellationRequested);
        run.AssertNoTenantWork();
        run.AssertSafeLogs();
    }

    [Fact]
    public async Task EachFailedTenantIsIsolatedAndARetryStartsFromTheFirstEntry()
    {
        using var run = new LocalRun(Policy(), TwoTenants);
        await AssertSanitizedFailureAsync(run, Incomplete);
        run.AssertAttempts(FirstId, SecondId);
        run.AssertRestored();
        run.AssertEntryErrors(1, 2);

        await AssertSanitizedFailureAsync(run, Incomplete);
        run.AssertAttempts(FirstId, SecondId, FirstId, SecondId);
        run.AssertRestored();
        run.AssertEntryErrors(1, 2, 1, 2);
    }

    [Fact]
    public async Task AStaleAccessorStopsResolutionAndThePreviousContextIsRestored()
    {
        using var run = new LocalRun(Policy(), TwoTenants, retainPrior: true);
        await AssertSanitizedFailureAsync(run, Incomplete);
        run.AssertAttempts();
        run.AssertBothSelected();
        run.AssertRestored();
        run.AssertEntryErrors(1, 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationDuringResolutionEndsTheRunBeforeTheNextTenant(bool ordinaryError)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var run = new LocalRun(Policy(), TwoTenants, onResolve: () =>
        {
            stop.Cancel();
            if (!ordinaryError)
            {
                stop.Token.ThrowIfCancellationRequested();
            }
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.Job.RunAsync(stop.Token));
        run.AssertAttempts(FirstId);
        run.AssertRestored();
        run.AssertSafeLogs();
    }

    private static AuditRetentionOptions Policy(string? invalid = null, int value = 0) => new()
    {
        Enabled = true,
        ActivityRetentionDays = invalid == "activity" ? value : 30,
        EntityChangeRetentionDays = invalid == "entity" ? value : 45,
        SecurityRetentionDays = invalid == "security" ? value : 60,
        ExceptionRetentionDays = invalid == "exception" ? value : 90,
        DeleteBatchSize = invalid == "batch" ? value : 20,
    };

    private static async Task AssertSanitizedFailureAsync(LocalRun run, string expected)
    {
        var error = await Record.ExceptionAsync(() => run.Job.RunAsync(TestContext.Current.CancellationToken));
        var failure = Assert.IsType<InvalidOperationException>(error);
        bool safe = string.Equals(expected, failure.Message, StringComparison.Ordinal) && failure.InnerException is null;
        Assert.True(safe, "The retention failure must use the safe public message without an inner exception.");
        run.AssertSafeLogs();
    }

    private static Task<IEnumerable<AppTenantInfo>> TwoTenants() =>
        Task.FromResult<IEnumerable<AppTenantInfo>>(
        [
            new AppTenantInfo(FirstId, FirstIdentifier),
            new AppTenantInfo(SecondId, SecondIdentifier),
        ]);

    private static IEnumerable<AppTenantInfo> PartialCatalog()
    {
        yield return new AppTenantInfo(FirstId, FirstIdentifier);
        throw new InvalidDataException(ProviderDetail);
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2025, 9, 10, 15, 0, 0, TimeSpan.Zero);
    }

    // Both possible context entry points fail locally, before creating any database or provider.
    private sealed class LocalRun : IDisposable
    {
        private readonly ServiceProvider services;
        private readonly AuditQueryTenant context;
        private readonly List<string?> attempts = [];
        private readonly Action? onResolve;
        private bool contextRequested;

        internal LocalRun(
            AuditRetentionOptions policy,
            Func<Task<IEnumerable<AppTenantInfo>>>? catalog = null,
            bool retainPrior = false,
            Action? onResolve = null)
        {
            this.onResolve = onResolve;
            context = new AuditQueryTenant(new AppTenantInfo(PreviousId, "previous-entry"), retainPrior);
            var registry = new ServiceCollection();
            registry.AddScoped<IMultiTenantStore<AppTenantInfo>>(_ =>
            {
                CatalogRequested = true;
                return new Catalog(catalog ?? EmptyCatalog);
            });
            registry.AddScoped<IMultiTenantContextAccessor<AppTenantInfo>>(_ => ResolveContext());
            registry.AddScoped<IMultiTenantContextAccessor>(_ => ResolveContext());
            registry.AddScoped<IMultiTenantContextSetter>(_ => ResolveContext());
            registry.AddScoped<AuditDbContext>(_ => throw ResolutionFailure());
            registry.AddScoped<IDbContextFactory<AuditDbContext>>(_ => throw ResolutionFailure());
            services = registry.BuildServiceProvider();
            Job = new AuditRetentionJob(services.GetRequiredService<IServiceScopeFactory>(), policy, new FixedTime(), Log);
        }

        internal AuditRetentionJob Job { get; }
        internal AuditTestLog<AuditRetentionJob> Log { get; } = new();
        internal bool CatalogRequested { get; private set; }

        public void Dispose() => services.Dispose();

        internal void AssertNoTenantServices()
        {
            Assert.False(CatalogRequested);
            AssertNoTenantWork();
        }

        internal void AssertNoTenantWork()
        {
            Assert.False(contextRequested);
            Assert.Empty(context.Selections);
            AssertAttempts();
        }

        internal void AssertBothSelected()
        {
            var selected = context.Selections.Where(id => id != PreviousId);
            Assert.True(selected.SequenceEqual([FirstId, SecondId]), "Both tenant selections must be attempted in order.");
        }

        internal void AssertRestored() => Assert.True(context.Restored, "The original tenant context was not restored.");

        internal void AssertAttempts(params string[] expected) =>
            Assert.True(attempts.SequenceEqual(expected), "Unexpected tenant identities or resolution order.");

        internal void AssertSafeLogs() =>
            Log.AssertSafe(ProviderDetail, FirstId, SecondId, FirstIdentifier, SecondIdentifier, PreviousId);

        internal void AssertEntryErrors(params int[] ordinals)
        {
            var errors = Log.At(LogLevel.Error).ToArray();
            Assert.Equal(ordinals.Length, errors.Length);
            for (int i = 0; i < ordinals.Length; i++)
            {
                Assert.True(errors[i].HasNumber(ordinals[i]), "An entry error did not identify its one-based catalog ordinal.");
            }
        }

        private static Task<IEnumerable<AppTenantInfo>> EmptyCatalog() =>
            Task.FromResult(Enumerable.Empty<AppTenantInfo>());

        private AuditQueryTenant ResolveContext()
        {
            contextRequested = true;
            return context;
        }

        private InvalidDataException ResolutionFailure()
        {
            attempts.Add(context.MultiTenantContext.TenantInfo?.Id);
            onResolve?.Invoke();
            return new InvalidDataException(ProviderDetail);
        }
    }

    private sealed class Catalog(Func<Task<IEnumerable<AppTenantInfo>>> load) : IMultiTenantStore<AppTenantInfo>
    {
        public Task<IEnumerable<AppTenantInfo>> GetAllAsync() => load();

        public async Task<IEnumerable<AppTenantInfo>> GetAllAsync(int take, int skip)
        {
            var tenants = await load();
            return tenants.Skip(skip).Take(take);
        }

        public Task<AppTenantInfo?> GetAsync(string id) => throw new NotSupportedException();
        public Task<AppTenantInfo?> GetByIdentifierAsync(string identifier) => throw new NotSupportedException();
        public Task<bool> AddAsync(AppTenantInfo tenantInfo) => throw new NotSupportedException();
        public Task<bool> UpdateAsync(AppTenantInfo tenantInfo) => throw new NotSupportedException();
        public Task<bool> RemoveAsync(string identifier) => throw new NotSupportedException();
    }
}
