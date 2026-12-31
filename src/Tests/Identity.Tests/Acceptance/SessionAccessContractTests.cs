using System.Threading.Channels;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Identity.Tests.Acceptance;

public sealed class SessionAccessContractTests
{
    private static readonly DateTime Instant = new(2033, 4, 7, 11, 30, 0, DateTimeKind.Utc);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnExpiredDeviceCanStillBeLocatedForLogoutButCannotRotate()
    {
        await using var accounts = new ScopedAccountStore("acme");
        await accounts.InitializeAsync();
        var user = new GhaylUser { UserName = "member", IsActive = true };
        var marker = Guid.NewGuid().ToString("N");
        var device = UserSession.Create(user.Id, marker, "192.0.2.15", "test-client", Instant);
        accounts.Database.Users.Add(user);
        accounts.Database.UserSessions.Add(device);
        await accounts.Database.SaveChangesAsync(Ct);
        var clock = Substitute.For<TimeProvider>();
        clock.GetUtcNow().Returns(new DateTimeOffset(Instant));
        var sessions = new SessionService(accounts.Database, Substitute.For<ICurrentUser>(), accounts.Selection,
            NullLogger<SessionService>.Instance, clock);

        Assert.Equal(device.Id, await sessions.GetSessionIdByRefreshTokenAsync(marker, Ct));
        var decision = await sessions.ResolveRotationAsync(user.Id, marker, Ct);
        Assert.False(decision.Valid);
        Assert.Equal(device.Id, decision.SessionId);
        Assert.True(await sessions.RevokeSessionForAdminAsync(device.Id, "operator", cancellationToken: Ct));
        Assert.Null(await sessions.GetSessionIdByRefreshTokenAsync(marker, Ct));
    }

    [Fact]
    public async Task GrantListAppliesBothFiltersBeforeTheLimitAndBreaksStartTimeTiesById()
    {
        await using var store = new IdentityAcceptanceStore();
        await store.InitializeAsync();
        var tied = Enumerable.Range(0, 501).Select(_ => Guid.NewGuid()).Order().ToArray();
        var newest = Guid.NewGuid();
        IReadOnlyList<ImpersonationGrantDto> minimum;
        IReadOnlyList<ImpersonationGrantDto> maximum;
        await using (var db = store.Open())
        {
            var clock = Substitute.For<TimeProvider>();
            clock.GetUtcNow().Returns(new DateTimeOffset(Instant));
            var grants = new ImpersonationGrantService(db, Substitute.For<HybridCache>(), clock);
            foreach (var id in tied.Reverse())
            {
                db.ImpersonationGrants.Add(Grant(id, "operator", "acme", Instant.AddMinutes(-1)));
            }

            db.ImpersonationGrants.AddRange(
                Grant(newest, "operator", "acme", Instant.AddSeconds(-5)),
                Grant(Guid.NewGuid(), "other", "acme", Instant),
                Grant(Guid.NewGuid(), "operator", "other", Instant));
            await db.SaveChangesAsync(Ct);

            minimum = await grants.ListAsync(ImpersonationGrantStatus.Active, "acme", "operator", 0, Ct);
            maximum = await grants.ListAsync(ImpersonationGrantStatus.Active, "acme", "operator", int.MaxValue, Ct);
        }

        Assert.Equal(newest, Assert.Single(minimum).Id);
        Assert.Equal(tied.Take(499).Prepend(newest), maximum.Select(grant => grant.Id));

        static ImpersonationGrant Grant(Guid id, string actor, string tenant, DateTime start) =>
            ImpersonationGrant.Create(id, id.ToString("N"), actor, null, "root", "member", null, tenant,
                "support", start, Instant.AddMinutes(1));
    }

    [Theory]
    [InlineData(null, null, "east-a,east-b,west-a")]
    [InlineData("east", null, "east-a,east-b")]
    [InlineData(null, "alpha", "east-a,west-a")]
    [InlineData("east", "beta", "east-b")]
    [InlineData("west", "beta", "")]
    [InlineData("  ", "alpha", "east-a,west-a")]
    [InlineData("east", "\t", "east-a,east-b")]
    [InlineData("\t", " ", "east-a,east-b,west-a")]
    [InlineData(" east", "alpha", "")]
    [InlineData("east", "alpha ", "")]
    public async Task GrantListIntersectsOnlyPresentCriteria(string? tenant, string? actor, string expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        await using var store = new IdentityAcceptanceStore();
        await store.InitializeAsync();
        await using var db = store.Open();
        var time = Substitute.For<TimeProvider>();
        time.GetUtcNow().Returns(new DateTimeOffset(Instant));
        db.ImpersonationGrants.AddRange(
            Active("east-a", "alpha", "east", 1),
            Active("east-b", "beta", "east", 2),
            Active("west-a", "alpha", "west", 3));
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var service = new ImpersonationGrantService(db, Substitute.For<HybridCache>(), time);
        var rows = await service.ListAsync(null, tenant, actor, 10, Ct);

        Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries), rows.Select(row => row.Jti));
        Assert.Empty(db.ChangeTracker.Entries<ImpersonationGrant>());

        static ImpersonationGrant Active(string jti, string source, string target, int age) =>
            ImpersonationGrant.Create(Guid.NewGuid(), jti, source, null, "root", "member", null, target,
                "service", Instant.AddMinutes(-age), Instant.AddMinutes(10));
    }

    [Fact]
    public async Task HourlyCleanupRetriesDiscoveryAndStopsWithoutAnotherRun()
    {
        var catalog = Substitute.For<IMultiTenantStore<AppTenantInfo>>();
        catalog.GetAllAsync().Returns(
            _ => Task.FromException<IEnumerable<AppTenantInfo>>(new InvalidOperationException("Catalog unavailable.")),
            _ => Task.FromResult<IEnumerable<AppTenantInfo>>([]));
        await using var services = new ServiceCollection().AddSingleton(catalog).BuildServiceProvider(validateScopes: true);
        var clock = new CleanupClock();
        using var host = new SessionCleanupHostedService(services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<SessionCleanupHostedService>.Instance, clock);

        await host.StartAsync(Ct);
        var first = await clock.NextHourAsync(Ct);
        await catalog.DidNotReceive().GetAllAsync();
        first();
        var retry = await clock.NextHourAsync(Ct);
        await catalog.Received(1).GetAllAsync();
        retry();
        _ = await clock.NextHourAsync(Ct);
        await host.StopAsync(Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.True(host.ExecuteTask!.IsCompletedSuccessfully);
        await catalog.Received(2).GetAllAsync();
    }

    private sealed class CleanupClock : TimeProvider
    {
        private readonly Channel<(TimeSpan Delay, Action Continue)> _scheduled =
            Channel.CreateUnbounded<(TimeSpan, Action)>();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ArgumentNullException.ThrowIfNull(callback);
            _scheduled.Writer.TryWrite((dueTime, () => callback(state)));
            return Substitute.For<ITimer>();
        }

        internal async Task<Action> NextHourAsync(CancellationToken ct)
        {
            var next = await _scheduled.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(10), ct);
            Assert.Equal(TimeSpan.FromHours(1), next.Delay);
            return next.Continue;
        }
    }
}
