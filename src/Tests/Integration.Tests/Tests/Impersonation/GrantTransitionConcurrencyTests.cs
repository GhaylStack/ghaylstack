using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Services;
using Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Integration.Tests.Tests.Impersonation;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class GrantTransitionConcurrencyTests(GhaylWebApplicationFactory factory)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FirstLockedTransitionSurvivesACompetingWriterOnTheOtherSelector(bool endFirst)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        // The host shares an Npgsql connection within each service scope.
        await using var scope = factory.Services.CreateAsyncScope();
        await using var firstScope = factory.Services.CreateAsyncScope();
        await using var secondScope = factory.Services.CreateAsyncScope();
        var cache = scope.ServiceProvider.GetRequiredService<HybridCache>();
        var pause = new PauseBeforeSave();
        await using var observer = Open(scope.ServiceProvider);
        await using var first = Open(firstScope.ServiceProvider, pause);
        await using var second = Open(secondScope.ServiceProvider);
        await first.Database.OpenConnectionAsync(ct);
        await second.Database.OpenConnectionAsync(ct);
        var firstPid = ((NpgsqlConnection)first.Database.GetDbConnection()).ProcessID;
        var secondPid = ((NpgsqlConnection)second.Database.GetDbConnection()).ProcessID;
        Assert.NotEqual(firstPid, secondPid);

        // PostgreSQL keeps microseconds. Use a whole second so persisted and
        // in-memory records can be compared without hiding metadata differences.
        var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var clock = new FixedClock(now);
        var reader = new ImpersonationGrantService(observer, cache, clock);
        var firstWriter = new ImpersonationGrantService(first, cache, clock);
        var secondWriter = new ImpersonationGrantService(second, cache, clock);
        var input = new CreateGrantInput(Guid.NewGuid().ToString("N"), "actor", null, "root",
            "member", null, "acme", "concurrent transitions", now.UtcDateTime, now.AddMinutes(10).UtcDateTime,
            null, null, null);
        var grant = await reader.CreateAsync(input, ct);
        try
        {
            var winner = TransitionAsync(firstWriter, endFirst);
            var waiting = TransitionWhenLockedAsync();
            var results = await Task.WhenAll(winner, waiting);
            var expected = endFirst
                ? grant with { Status = ImpersonationGrantStatus.Ended, EndedAtUtc = now.UtcDateTime }
                : grant with
                {
                    Status = ImpersonationGrantStatus.Revoked, RevokedAtUtc = now.UtcDateTime,
                    RevokedByUserId = "reviewer", RevokeReason = "confirmed"
                };
            Assert.All(results, result => Assert.Equal(expected, result));
            Assert.Equal(expected, await reader.GetByIdAsync(grant.Id, ct));
            Assert.True(await reader.IsRevokedOrEndedAsync(grant.Jti, ct));
        }
        finally
        {
            await observer.ImpersonationGrants.Where(row => row.Id == grant.Id)
                .ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        }

        async Task<ImpersonationGrantDto?> TransitionAsync(ImpersonationGrantService grants, bool end)
        {
            return end
                ? await grants.MarkEndedByJtiAsync(grant.Jti, ct)
                : await grants.RevokeAsync(grant.Id, "reviewer", null, "confirmed", ct);
        }

        async Task<ImpersonationGrantDto?> TransitionWhenLockedAsync()
        {
            await pause.Ready.Task.WaitAsync(ct);
            var competing = TransitionAsync(secondWriter, !endFirst);
            bool blocked = false;
            ImpersonationGrantDto? result;
            try
            {
                // Do not infer overlap from a sleep. Verify contention between
                // these two fixture connections before releasing the writer.
                var isBlocked = observer.Database.SqlQuery<bool>(
                    $"SELECT {firstPid} = ANY(pg_blocking_pids({secondPid})) AS \"Value\"");
                while (!competing.IsCompleted)
                {
                    blocked = await isBlocked.SingleAsync(ct);
                    if (blocked) break;
                    await Task.Delay(TimeSpan.FromMilliseconds(20), ct);
                }
            }
            finally
            {
                pause.Release.TrySetResult();
                result = await competing;
            }

            Assert.True(blocked, "The second selector never waited for the first writer.");
            return result;
        }
    }

    private static IdentityDbContext Open(IServiceProvider services, params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>(
            services.GetRequiredService<DbContextOptions<IdentityDbContext>>())
            .AddInterceptors(interceptors).Options;
        var tenant = new StaticMultiTenantContextAccessor<AppTenantInfo>(
            new(MultitenancyConstants.Root.Id, MultitenancyConstants.Root.Name));
        return new IdentityDbContext(tenant, options, services.GetRequiredService<IOptions<DatabaseOptions>>(),
            services.GetRequiredService<IHostEnvironment>());
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class PauseBeforeSave : SaveChangesInterceptor
    {
        internal TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Ready.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return result;
        }
    }
}
