using GhaylStack.Framework.Caching;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.Extensions.Caching.Hybrid;
using Npgsql;
using static Integration.Tests.Tests.Impersonation.GrantStoreFixture;

namespace Integration.Tests.Tests.Impersonation;

public sealed partial class PostgreSqlImpersonationTests
{
    [Fact]
    public async Task TwoEndRequestsWaitingOnTheSameGrantReturnExactlyOneReplacement()
    {
        var attempt = await StartAsync(Dedicated, Dedicated);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var ct = deadline.Token;
        await using var owner = new NpgsqlConnection(stores.PrimaryConnection);
        await using var observer = new NpgsqlConnection(stores.PrimaryConnection);
        await owner.OpenAsync(ct);
        await observer.OpenAsync(ct);
        Assert.NotEqual(owner.ProcessID, observer.ProcessID);

        // Keep both requests past bearer authentication but short of the first durable change.
        await using var transaction = await owner.BeginTransactionAsync(ct);
        await using var hold = new NpgsqlCommand(
            """SELECT "Id" FROM identity."ImpersonationGrants" WHERE "Id" = @id FOR UPDATE""",
            owner, transaction);
        hold.Parameters.AddWithValue("id", attempt.Grant.Id);
        Assert.Equal(attempt.Grant.Id, await hold.ExecuteScalarAsync(ct));
        using var left = Client(stores.Primary, attempt.Access, Dedicated);
        using var right = Client(stores.Peer, attempt.Access, Dedicated);
        var first = left.PostAsync(End, null, ct);
        var second = right.PostAsync(End, null, ct);
        bool overlapped;
        try
        {
            overlapped = await BothBlockedAsync(observer, owner.ProcessID, first, second, ct);
        }
        finally
        {
            await transaction.RollbackAsync(_ct);
        }

        using var a = await first;
        using var b = await second;
        Assert.True(overlapped, "Both requests must reach the locked grant before it is released.");
        var (success, denied) = a.StatusCode == HttpStatusCode.OK ? (a, b) : (b, a);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        var restored = await VerifyReturnAsync(attempt, success);
        using var refresh = await RefreshAsync(restored, Root);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
    }

    // The second writer may queue behind the first writer's tuple lock. Follow the
    // blocking chain from the fixture's backend rather than counting arbitrary lock waits.
    private static async Task<bool> BothBlockedAsync(
        NpgsqlConnection observer, int owner, Task first, Task second, CancellationToken ct)
    {
        await using var probe = new NpgsqlCommand("""
            WITH RECURSIVE waiting(pid) AS (
                SELECT @owner
                UNION
                SELECT a.pid FROM pg_stat_activity AS a
                JOIN waiting AS w ON w.pid = ANY(pg_blocking_pids(a.pid))
                WHERE a.datname = current_database()
            )
            SELECT count(*) = 3 FROM waiting
            """, observer);
        probe.Parameters.AddWithValue("owner", owner);
        while (!first.IsCompleted && !second.IsCompleted)
        {
            if (await probe.ExecuteScalarAsync(ct) is true) return true;
        }

        return false;
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("missing")]
    [InlineData("expired")]
    [InlineData("rebound")]
    public async Task WarmAndColdChecksDenyWhenOnlyTheDedicatedCopyMatches(string change)
    {
        var attempt = await StartAsync(Dedicated, Root);
        var copy = await AddLocalGrantAsync(attempt, _actor);
        var id = attempt.Grant.Id;
        if (change == "revoked")
        {
            var revoked = await stores.WithTenantAsync(Dedicated, provider =>
                provider.GetRequiredService<IImpersonationGrantService>()
                    .RevokeAsync(id, _actor, null, "Fixture complete", _ct), _ct);
            Assert.Equal(ImpersonationGrantStatus.Revoked, revoked.Status);
            Assert.NotNull((await ReadAsync(Root, id)).RevokedAtUtc);
        }
        else
        {
            int affected = await stores.WithDatabaseAsync(Root, db =>
            {
                var row = db.ImpersonationGrants.Where(item => item.Id == id);
                var different = Guid.NewGuid().ToString("D");
                return change switch
                {
                    "missing" => row.ExecuteDeleteAsync(_ct),
                    "expired" => row.ExecuteUpdateAsync(set =>
                        set.SetProperty(item => item.ExpiresAtUtc, attempt.Grant.StartedAtUtc), _ct),
                    "rebound" => row.ExecuteUpdateAsync(set =>
                        set.SetProperty(item => item.ActorUserId, different), _ct),
                    _ => throw new InvalidOperationException("Unknown grant change.")
                };
            }, _ct);
            Assert.Equal(1, affected);
        }

        // The peer cached the original active decision. Its next request must still consult the store.
        await AssertDeniedAsync(stores.Peer, attempt);
        Assert.False(await AllowedInTargetScopeAsync(attempt));
        await AssertDeniedAsync(stores.Primary, attempt);
        string key = CacheKeys.ImpersonationGrantStatus(attempt.Grant.Jti);
        await stores.Primary.Services.GetRequiredService<HybridCache>().RemoveAsync(key, _ct);
        await stores.Peer.Services.GetRequiredService<HybridCache>().RemoveAsync(key, _ct);
        Assert.False(await AllowedInTargetScopeAsync(attempt));
        await AssertDeniedAsync(stores.Peer, attempt);
        Assert.False((await ReadAsync(Dedicated, copy)).IsTerminal);
        Assert.Equal(0, stores.EndCount(_actor));
        Assert.Equal(SessionId(attempt.Operator.AccessToken), Assert.Single(await HomeSessionsAsync()));
        await AssertNoTargetCredentialsAsync(attempt);
    }

    [Fact]
    public async Task AMatchingDedicatedSessionCannotAuthorizeTheRevokedOperatorCredential()
    {
        var attempt = await StartAsync(Dedicated, Root);
        using var client = Client(stores.Peer, attempt.Access, Dedicated);
        using var response = await client.PostAsync(End, null, _ct);
        var restored = await VerifyReturnAsync(attempt, response);
        var principal = await AuthenticateAsync(restored.AccessToken);
        var id = SessionId(restored.AccessToken);
        await stores.WithDatabaseAsync(Dedicated, db =>
        {
            db.UserSessions.Add(UserSession.Create(_actor, Guid.NewGuid().ToString("N"), "192.0.2.1",
                "Fixture", restored.RefreshTokenExpiresAt, sessionId: id));
            return db.SaveChangesAsync(_ct);
        }, _ct);
        bool revoked = await stores.WithTenantAsync(Root, provider =>
            provider.GetRequiredService<ISessionService>().RevokeSessionForAdminAsync(id, _actor, null, _ct), _ct);
        Assert.True(revoked);
        Assert.True(await stores.WithDatabaseAsync(Dedicated, db => db.UserSessions
            .AnyAsync(s => s.Id == id && s.UserId == _actor && !s.IsRevoked, _ct), _ct));
        Assert.False(await stores.WithTenantAsync(Dedicated, provider =>
            SessionAccess.IsAllowedAsync(principal, provider, _ct), _ct));
        using var replay = Client(stores.Peer, restored.AccessToken, Dedicated);
        using var profile = await replay.GetAsync(Profile, _ct);
        Assert.Equal(HttpStatusCode.Unauthorized, profile.StatusCode);
        using var refresh = await RefreshAsync(restored, Root);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }
}
