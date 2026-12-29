using System.Collections.Concurrent;
using System.Diagnostics;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain.Events;
using Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Integration.Tests.Tests.Sessions;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class AdminSessionContentionTests(GhaylWebApplicationFactory factory) : IAsyncLifetime
{
    private const string Root = TestConstants.RootTenantId;
    private const string Mine = TestConstants.IdentityBasePath + "/sessions/me";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly List<string> _accounts = [];
    private Revocations _events = null!;
    private IDisposable? _subscription;
    private HttpClient _admin = null!;
    private HttpClient _original = null!;
    private HttpClient _sibling = null!;
    private HttpClient _other = null!;
    private Device _actor = null!;
    private Device _target = null!;
    private Device _retained = null!;
    private Device _unrelated = null!;

    private string ConnectionString =>
        factory.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        var auth = new AuthHelper(factory);
        _admin = await auth.CreateRootAdminClientAsync(_ct);
        _actor = await CurrentAsync(_admin);
        var first = await IdentityUserSeeder.CreateLoginableUserAsync(factory, _admin, "race-owner");
        _accounts.Add(first.UserId);
        var second = await IdentityUserSeeder.CreateLoginableUserAsync(factory, _admin, "race-other");
        _accounts.Add(second.UserId);

        _original = await auth.CreateAuthenticatedClientAsync(first.Email, first.Password, ct: _ct);
        _sibling = await auth.CreateAuthenticatedClientAsync(first.Email, first.Password, ct: _ct);
        _other = await auth.CreateAuthenticatedClientAsync(second.Email, second.Password, ct: _ct);
        _target = await CurrentAsync(_original);
        _retained = await CurrentAsync(_sibling);
        _unrelated = await CurrentAsync(_other);
        Assert.True(_target.UserId == first.UserId && _retained.UserId == first.UserId &&
            _unrelated.UserId == second.UserId && first.UserId != second.UserId);
        Assert.NotEqual(_target.Id, _retained.Id);
        await AssertListedAsync(first.UserId, _target.Id, _retained.Id);
        await AssertListedAsync(second.UserId, _unrelated.Id);

        using var scope = factory.Services.CreateScope();
        var tenant = await scope.ServiceProvider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>()
            .GetAsync(Root).WaitAsync(_ct);
        scope.ServiceProvider.GetRequiredService<IMultiTenantContextSetter>()
            .MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var updates = db.GetService<IDiagnosticsLogger<DbLoggerCategory.Update>>();
        var source = Assert.IsType<DiagnosticListener>(updates.DiagnosticSource);
        _events = new Revocations(_target, _retained, _unrelated, _actor);
        _subscription = source.Subscribe(_events, static key => key == CoreEventId.SaveChangesStarting.Name);
    }

    public async ValueTask DisposeAsync()
    {
        _subscription?.Dispose();
        _admin?.Dispose();
        _original?.Dispose();
        _sibling?.Dispose();
        _other?.Dispose();
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(cleanup.Token);
        // The identity FK cascades to these accounts' devices, including a rebound row.
        await using var remove = new NpgsqlCommand("""
            DELETE FROM identity."Users" WHERE "TenantId" = @root AND "Id" = ANY(@users);
            DELETE FROM identity."UserSessions"
            WHERE "TenantId" = @root AND "Id" = @admin AND "UserId" = @actor;
            """, connection);
        remove.Parameters.AddWithValue("root", Root);
        remove.Parameters.AddWithValue("users", _accounts.ToArray());
        remove.Parameters.AddWithValue("admin", _actor?.Id ?? Guid.Empty);
        remove.Parameters.AddWithValue("actor", _actor?.UserId ?? string.Empty);
        await remove.ExecuteNonQueryAsync(cleanup.Token);
    }

    [Fact]
    public async Task TwoWaitingAdminDeletesRevokeOnceAndReplayDoesNotWrite()
    {
        var statuses = await ContendAsync(2);
        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NotFound], statuses.Order().ToArray());
        var version = await ReadVersionAsync(_target.UserId, Root, revoked: true);
        Assert.Equal(HttpStatusCode.NotFound, await DeleteAsync(_ct));
        Assert.Equal(version, await ReadVersionAsync(_target.UserId, Root, revoked: true));
        Assert.True(Assert.Single(_events.Observed));
        await AssertUnaffectedAsync();
        await AssertListedAsync(_unrelated.UserId, _unrelated.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WaitingAdminDeleteCannotFollowAChangedOwnerOrTenant(bool changeTenant)
    {
        // Change one selector at a time. Keeping the user ID across the tenant move
        // makes an owner-only check insufficient even in a shared database.
        var owner = changeTenant ? _target.UserId : _unrelated.UserId;
        var tenant = changeTenant ? $"race-{Guid.NewGuid():N}" : Root;
        string? movedVersion = null;
        var statuses = await ContendAsync(1, async (connection, transaction, ct) =>
        {
            await using var move = new NpgsqlCommand("""
                UPDATE identity."UserSessions" SET "UserId" = @owner, "TenantId" = @tenant
                WHERE "Id" = @id AND "UserId" = @original AND "TenantId" = @root
                RETURNING xmin::text
                """, connection, transaction);
            BindOriginal(move);
            move.Parameters.AddWithValue("owner", owner);
            move.Parameters.AddWithValue("tenant", tenant);
            movedVersion = Assert.IsType<string>(await move.ExecuteScalarAsync(ct));
        });

        Assert.Equal(HttpStatusCode.NotFound, Assert.Single(statuses));
        Assert.Equal(HttpStatusCode.NotFound, await DeleteAsync(_ct));
        Assert.Equal(movedVersion, await ReadVersionAsync(owner, tenant, revoked: false));
        Assert.Empty(_events.Observed);
        await AssertUnaffectedAsync();
        await AssertListedAsync(_unrelated.UserId, changeTenant ? [_unrelated.Id] : [_unrelated.Id, _target.Id]);
    }

    private async Task<HttpStatusCode[]> ContendAsync(int writers,
        Func<NpgsqlConnection, NpgsqlTransaction, CancellationToken, Task>? whileBlocked = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var ct = deadline.Token;
        await using var gate = new NpgsqlConnection(ConnectionString);
        await using var observer = new NpgsqlConnection(ConnectionString);
        await gate.OpenAsync(ct);
        await observer.OpenAsync(ct);
        Task<HttpStatusCode>[] pending = [];
        HttpStatusCode[] statuses;
        try
        {
            await using var transaction = await gate.BeginTransactionAsync(ct);
            await using var hold = new NpgsqlCommand("""
                SELECT 1 FROM identity."UserSessions"
                WHERE "Id" = @id AND "UserId" = @original AND "TenantId" = @root AND NOT "IsRevoked"
                FOR UPDATE
                """, gate, transaction);
            BindOriginal(hold);
            Assert.Equal(1, await hold.ExecuteScalarAsync(ct));
            pending = Enumerable.Range(0, writers).Select(_ => DeleteAsync(ct)).ToArray();
            await WaitForLockChainAsync(observer, gate.ProcessID, pending, ct);
            if (whileBlocked is not null) await whileBlocked(gate, transaction, ct);
            await transaction.CommitAsync(ct);
        }
        finally
        {
            // Dispose/roll back the lock before draining requests, even on failure.
            statuses = await Task.WhenAll(pending);
        }

        return statuses;
    }

    private static async Task WaitForLockChainAsync(NpgsqlConnection observer, int gate,
        Task<HttpStatusCode>[] pending, CancellationToken ct)
    {
        // A writer may queue behind the first writer's tuple lock. Only count
        // descendants of the backend that locked this one fixture row.
        await using var probe = new NpgsqlCommand("""
            WITH RECURSIVE waiting(pid) AS (
                SELECT @gate
                UNION
                SELECT a.pid FROM pg_stat_activity a
                JOIN waiting w ON w.pid = ANY(pg_blocking_pids(a.pid))
                WHERE a.datname = current_database()
            )
            SELECT count(*) - 1 FROM waiting
            """, observer);
        probe.Parameters.AddWithValue("gate", gate);
        while (true)
        {
            Assert.False(pending.Any(t => t.IsCompleted), "A DELETE returned before reaching the row lock.");
            if (await probe.ExecuteScalarAsync(ct) is long count && count == pending.Length) return;
            await Task.Delay(20, ct);
        }
    }

    private void BindOriginal(NpgsqlCommand command)
    {
        command.Parameters.AddWithValue("id", _target.Id);
        command.Parameters.AddWithValue("original", _target.UserId);
        command.Parameters.AddWithValue("root", Root);
    }

    private async Task<string> ReadVersionAsync(string owner, string tenant, bool revoked)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(_ct);
        await using var read = new NpgsqlCommand("""
            SELECT xmin::text FROM identity."UserSessions"
            WHERE "Id" = @id AND "TenantId" = @tenant AND "UserId" = @owner
              AND "IsRevoked" = @revoked AND ("RevokedAt" IS NOT NULL) = @revoked
              AND CASE WHEN @revoked THEN "RevokedBy" = @actor AND length("RevokedReason") > 0
                       ELSE "RevokedBy" IS NULL AND "RevokedReason" IS NULL END
            """, connection);
        read.Parameters.AddWithValue("id", _target.Id);
        read.Parameters.AddWithValue("tenant", tenant);
        read.Parameters.AddWithValue("owner", owner);
        read.Parameters.AddWithValue("actor", _actor.UserId);
        read.Parameters.AddWithValue("revoked", revoked);
        return Assert.IsType<string>(await read.ExecuteScalarAsync(_ct));
    }

    private async Task<HttpStatusCode> DeleteAsync(CancellationToken ct)
    {
        using var response = await _admin.DeleteAsync($"{ListPath(_target.UserId)}/{_target.Id}", ct);
        return response.StatusCode;
    }

    private async Task AssertUnaffectedAsync()
    {
        using var stale = await _original.GetAsync(Mine, _ct);
        Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);
        Assert.Equal(_retained.Id, (await CurrentAsync(_sibling)).Id);
        Assert.Equal(_unrelated.Id, (await CurrentAsync(_other)).Id);
        await AssertListedAsync(_target.UserId, _retained.Id);
    }

    private static string ListPath(string owner) => $"{TestConstants.IdentityBasePath}/users/{owner}/sessions";

    private async Task AssertListedAsync(string owner, params Guid[] expected)
    {
        var rows = await ListAsync(_admin, ListPath(owner));
        Assert.True(rows.All(s => s.UserId == owner && s.IsActive));
        Assert.Equal(expected.Order(), rows.Select(s => s.Id).Order());
    }

    private async Task<Device> CurrentAsync(HttpClient client)
    {
        var rows = await ListAsync(client, Mine);
        return rows.Single(s => s.IsCurrentSession && s.IsActive);
    }

    // Deliberately omit contact fields, addresses and all credential data from assertions.
    private sealed record Device(Guid Id, string UserId, bool IsCurrentSession, bool IsActive);

    private async Task<Device[]> ListAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, _ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.IsType<Device[]>(await response.Content.ReadFromJsonAsync<Device[]>(_ct));
    }

    // These are in-process events. Observe the pending batch before the production
    // interceptor clears it. Record only whether each event has the right binding.
    private sealed class Revocations(Device target, Device retained, Device other, Device actor)
        : IObserver<KeyValuePair<string, object?>>
    {
        internal ConcurrentQueue<bool> Observed { get; } = new();

        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (value.Key != CoreEventId.SaveChangesStarting.Name ||
                value.Value is not DbContextEventData { Context: IdentityDbContext db }) return;
            foreach (var row in db.UserSessions.Local)
            {
                if (row.Id != target.Id && row.Id != retained.Id && row.Id != other.Id) continue;
                foreach (var change in row.DomainEvents.OfType<SessionRevokedEvent>())
                {
                    Observed.Enqueue(change.SessionId == target.Id && change.UserId == target.UserId &&
                        change.TenantId == Root && change.RevokedBy == actor.UserId &&
                        !string.IsNullOrWhiteSpace(change.Reason));
                }
            }
        }

        public void OnError(Exception error) { /* The HTTP result also has to succeed. */ }
        public void OnCompleted() { /* The test owns the subscription. */ }
    }
}
