using System.Security.Claims;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Domain.Events;
using GhaylStack.Modules.Identity.Localization;
using GhaylStack.Modules.Identity.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Identity.Tests.Services;

public sealed class SessionLifecycleTests : IAsyncLifetime
{
    private const string Home = "acme";
    private const string Away = "globex";
    private const string Ip = "192.0.2.18";
    private const string Phone = "Mozilla/5.0 (iPhone; CPU iPhone OS 17_2 like Mac OS X) "
        + "AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.2 Mobile/15E148 Safari/604.1";
    private static readonly DateTime Now = new(2035, 5, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Expiry = Now.AddDays(1);
    private static readonly string Owner = Guid.NewGuid().ToString("D");
    private static readonly string Peer = Guid.NewGuid().ToString("D");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenants =
        Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
    private readonly ICurrentUser _current = Substitute.For<ICurrentUser>();
    private readonly TimeProvider _clock = Substitute.For<TimeProvider>();
    private IdentityDbContext _db = null!;
    private SessionService _service = null!;

    public async ValueTask InitializeAsync()
    {
        await _connection.OpenAsync(Ct);
        SetTenant(Home);
        _clock.GetUtcNow().Returns(new DateTimeOffset(Now));
        _current.IsAuthenticated().Returns(true);
        _current.GetUserId().Returns(Guid.Parse(Owner));
        _current.GetTenant().Returns(Home);
        _db = OpenContext();
        await _db.Database.EnsureCreatedAsync(Ct);
        _db.Users.AddRange(Account(Owner, "rayan"), Account(Peer, "salim"));
        await _db.SaveChangesAsync(Ct);
        _service = new SessionService(_db, _current, _tenants, NullLogger<SessionService>.Instance, _clock);
    }

    public async ValueTask DisposeAsync()
    {
        if (_db is not null)
        {
            await _db.DisposeAsync();
        }

        await _connection.DisposeAsync();
    }

    private void SetTenant(string id)
    {
        var scope = new MultiTenantContext<AppTenantInfo>(new AppTenantInfo(id, id) { IsActive = true });
        _tenants.MultiTenantContext.Returns(scope);
        ((IMultiTenantContextAccessor)_tenants).MultiTenantContext.Returns(scope);
    }

    private IdentityDbContext OpenContext() => new(_tenants,
        new DbContextOptionsBuilder<IdentityDbContext>().UseSqlite(_connection).Options,
        Options.Create(new DatabaseOptions()), Substitute.For<IHostEnvironment>());

    private static GhaylUser Account(string id, string name) =>
        new() { Id = id, UserName = name, Email = name + "@example.test", IsActive = true };

    [Fact]
    public async Task Created_device_has_safe_metadata_and_only_one_unambiguous_claim_marks_it_current()
    {
        var phone = await _service.CreateSessionAsync(Owner, "phone-fingerprint", Ip, Phone, Expiry, Ct);
        var other = Guid.NewGuid();
        var desktop = await _service.CreateSessionAsync(other, Owner, "desktop-fingerprint", Ip, "Desktop", Expiry, Ct);

        phone.Id.ShouldNotBe(Guid.Empty);
        phone.IsCurrentSession.ShouldBeTrue();
        phone.IsActive.ShouldBeTrue();
        phone.DeviceType.ShouldBe("Mobile");
        phone.OperatingSystem.ShouldBe("iOS");
        phone.OsVersion.ShouldBe("17");
        desktop.Id.ShouldBe(other);
        desktop.DeviceType.ShouldBe("Desktop");

        var claim = new Claim(ClaimConstants.SessionId, phone.Id.ToString("D"));
        _current.GetUserClaims().Returns([claim]);
        var personal = await _service.GetUserSessionsAsync(Owner, Ct);
        personal.Count.ShouldBe(2);
        personal.Single(s => s.IsCurrentSession).Id.ShouldBe(phone.Id);
        personal.ShouldAllBe(s => s.UserEmail == null && s.UserName == null);
        var json = JsonSerializer.Serialize(personal);
        json.ShouldNotContain("fingerprint");
        json.ShouldNotContain("AppleWebKit");

        _current.GetUserClaims().Returns([claim, claim]);
        (await _service.GetUserSessionsAsync(Owner, Ct)).ShouldAllBe(s => !s.IsCurrentSession);
    }

    private async Task<Guid> AddAsync(string marker, string? user = null, DateTime? expires = null, string ip = Ip)
    {
        var dto = await _service.CreateSessionAsync(user ?? Owner, marker, ip, Phone, expires ?? Expiry, Ct);
        return dto.Id;
    }

    private async Task<Guid> AddForeignAsync(string marker, DateTime? expires = null)
    {
        SetTenant(Away);
        try
        {
            await using var db = OpenContext();
            var account = Account(Guid.NewGuid().ToString("D"), "rayan");
            db.Users.Add(account);
            var row = UserSession.Create(account.Id, marker, Ip, Phone, expires ?? Expiry);
            db.UserSessions.Add(row);
            await db.SaveChangesAsync(Ct);
            return row.Id;
        }
        finally
        {
            SetTenant(Home);
        }
    }

    private Task<UserSession> ReadAsync(Guid id) =>
        _db.UserSessions.AsNoTracking().SingleAsync(s => s.Id == id, Ct);

    [Fact]
    public async Task Directory_search_and_paging_count_only_visible_devices_and_keep_inactive_details()
    {
        var foreign = await AddForeignAsync("foreign");
        var active = await AddAsync("phone");
        var expired = await AddAsync("expired", expires: Now);
        var revoked = await AddAsync("old");
        await AddAsync("peer", Peer, ip: "192.0.2.40");
        (await _service.RevokeSessionForAdminAsync(revoked, Peer, cancellationToken: Ct)).ShouldBeTrue();
        await _db.UserSessions.Where(s => s.Id == revoked)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastActivityAt, Now.AddDays(-2)), Ct);
        await _db.UserSessions.Where(s => s.Id == expired)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastActivityAt, Now.AddDays(-1)), Ct);
        await _db.UserSessions.Where(s => s.Id == active)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastActivityAt, Now), Ct);

        var page = await _service.GetTenantSessionsAsync(true, "  RaYa  ", 1, 1, Ct);
        page.TotalCount.ShouldBe(3);
        page.Items.Single().Id.ShouldBe(expired);
        page.Items.Single().IsActive.ShouldBeFalse();
        var byEmail = await _service.GetTenantSessionsAsync(false, "N@EXAMPLE", -1, 0, Ct);
        byEmail.TotalCount.ShouldBe(1);
        byEmail.Items.Single().Id.ShouldBe(active);
        var byIp = await _service.GetTenantSessionsAsync(false, "2.18", 0, 10, Ct);
        byIp.Items.Single().Id.ShouldBe(active);
        var admin = (await _service.GetUserSessionsForAdminAsync(Owner, Ct)).Single();
        admin.UserName.ShouldBe("rayan");
        admin.UserEmail.ShouldBe("rayan@example.test");
        admin.IsCurrentSession.ShouldBeFalse();
        (await _service.GetUserSessionsAsync(Owner, Ct)).Single().Id.ShouldBe(active);

        var detail = await _service.GetSessionAsync(revoked, Ct);
        detail.ShouldNotBeNull().IsActive.ShouldBeFalse();
        detail.UserId.ShouldBe(Owner);
        (await _service.GetSessionAsync(foreign, Ct)).ShouldBeNull();
        (await _service.RevokeSessionForAdminAsync(foreign, Peer, cancellationToken: Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task Personal_operations_bind_both_subject_and_actor_and_return_localized_denials()
    {
        var mine = await AddAsync("mine");
        var theirs = await AddAsync("theirs", Peer);

        await DeniedAsync(() => _service.GetUserSessionsAsync(Peer, Ct), "Identity.CannotViewOthersSessions");
        await DeniedAsync(() => _service.RevokeSessionAsync(theirs, Owner, cancellationToken: Ct),
            "Identity.CannotRevokeOthersSession");
        await DeniedAsync(() => _service.RevokeSessionAsync(mine, Peer, cancellationToken: Ct),
            "Identity.CannotRevokeOthersSession");
        await DeniedAsync(() => _service.RevokeAllSessionsAsync(Peer, Owner, cancellationToken: Ct),
            "Identity.CannotRevokeOthersSessions");
        await DeniedAsync(() => _service.RevokeAllSessionsAsync(Owner, Peer, cancellationToken: Ct),
            "Identity.CannotRevokeOthersSessions");

        _current.GetTenant().Returns(Away);
        var mismatch = await Should.ThrowAsync<UnauthorizedException>(() => _service.GetUserSessionsAsync(Owner, Ct));
        mismatch.MessageKey.ShouldBe("Error.InvalidTenant");
        (await ReadAsync(mine)).IsRevoked.ShouldBeFalse();
        (await ReadAsync(theirs)).IsRevoked.ShouldBeFalse();

        static async Task DeniedAsync(Func<Task> operation, string key)
        {
            var error = await Should.ThrowAsync<LocalizedUnauthorizedAccessException>(operation);
            error.MessageKey.ShouldBe(key);
            error.ResourceSource.ShouldBe(typeof(IdentityResources));
        }
    }

    [Fact]
    public async Task Revoke_once_reloads_a_stale_device_clears_delivery_and_records_the_original_actor()
    {
        var id = await AddAsync("mine");
        await _db.UserSessions.Where(s => s.Id == id).ExecuteUpdateAsync(set => set
            .SetProperty(s => s.ProtectedDeviceToken, "synthetic-device")
            .SetProperty(s => s.ExpiresAt, Expiry.AddDays(2)), Ct);

        (await _service.RevokeSessionAsync(id, Owner, cancellationToken: Ct)).ShouldBeTrue();
        var revoked = await ReadAsync(id);
        revoked.IsRevoked.ShouldBeTrue();
        revoked.RevokedBy.ShouldBe(Owner);
        revoked.RevokedReason.ShouldBe("User requested");
        revoked.ProtectedDeviceToken.ShouldBeNull();
        revoked.ExpiresAt.ShouldBe(Expiry.AddDays(2));
        var signal = _db.UserSessions.Local.Single(s => s.Id == id)
            .DomainEvents.Single().ShouldBeOfType<SessionRevokedEvent>();
        signal.SessionId.ShouldBe(id);
        signal.TenantId.ShouldBe(Home);
        signal.RevokedBy.ShouldBe(Owner);

        (await _service.RevokeSessionForAdminAsync(id, Peer, "later", Ct)).ShouldBeFalse();
        (await ReadAsync(id)).RevokedBy.ShouldBe(Owner);
        (await _service.GetUserSessionsAsync(Owner, Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Personal_batch_keeps_the_exception_and_admin_batch_only_changes_remaining_owner_devices()
    {
        var keep = await AddAsync("current");
        var second = await AddAsync("second");
        var third = await AddAsync("third");
        var other = await AddAsync("peer", Peer);
        var unrelated = _db.UserSessions.Local.Single(s => s.Id == other);

        (await _service.RevokeAllSessionsAsync(Owner, Owner, keep, "sign out elsewhere", Ct)).ShouldBe(2);
        (await ReadAsync(keep)).IsRevoked.ShouldBeFalse();
        (await ReadAsync(second)).RevokedReason.ShouldBe("sign out elsewhere");
        (await ReadAsync(third)).RevokedBy.ShouldBe(Owner);
        (await _service.RevokeAllSessionsAsync(Owner, Owner, keep, cancellationToken: Ct)).ShouldBe(0);

        (await _service.RevokeAllSessionsForAdminAsync(Owner, Peer, cancellationToken: Ct)).ShouldBe(1);
        (await ReadAsync(keep)).RevokedBy.ShouldBe(Peer);
        (await ReadAsync(keep)).RevokedReason.ShouldBe("Admin requested");
        (await ReadAsync(second)).RevokedBy.ShouldBe(Owner);
        (await ReadAsync(other)).IsRevoked.ShouldBeFalse();
        _db.UserSessions.Local.Single(s => s.Id == other).ShouldBeSameAs(unrelated);
    }

    [Fact]
    public async Task Scoped_revocation_rechecks_the_expected_owner_actor_and_tenant()
    {
        var id = await AddAsync("peer", Peer);
        (await _service.RevokeOwnedSessionAsync(id, Owner, Owner, Home, "review", Ct)).ShouldBeFalse();
        (await _service.RevokeOwnedSessionAsync(id, Peer, Owner, Away, "review", Ct)).ShouldBeFalse();
        (await _service.RevokeOwnedSessionAsync(id, Peer, Peer, Home, "review", Ct)).ShouldBeFalse();
        _current.GetTenant().Returns(Away);
        (await _service.RevokeOwnedSessionAsync(id, Peer, Owner, Home, "review", Ct)).ShouldBeFalse();
        (await ReadAsync(id)).IsRevoked.ShouldBeFalse();

        _current.GetTenant().Returns(Home);
        (await _service.RevokeOwnedSessionAsync(id, Peer, Owner, Home, "review", Ct)).ShouldBeTrue();
        (await ReadAsync(id)).RevokedReason.ShouldBe("review");
    }

    [Fact]
    public async Task Cleanup_removes_only_devices_older_than_the_retention_window_in_this_tenant()
    {
        var cutoff = Now.AddDays(-30);
        var foreign = await AddForeignAsync("foreign", cutoff.AddDays(-1));
        var expired = await AddAsync("expired", expires: cutoff.AddTicks(-1));
        var retained = await AddAsync("retained", expires: cutoff);
        var active = await AddAsync("current");
        await _service.CleanupExpiredSessionsAsync(Ct);
        await _service.CleanupExpiredSessionsAsync(Ct);

        (await _service.GetSessionAsync(expired, Ct)).ShouldBeNull();
        (await _service.GetSessionAsync(retained, Ct)).ShouldNotBeNull().IsActive.ShouldBeFalse();
        (await _service.GetSessionAsync(active, Ct)).ShouldNotBeNull().IsActive.ShouldBeTrue();
        SetTenant(Away);
        await using var other = OpenContext();
        (await other.UserSessions.SingleAsync(Ct)).Id.ShouldBe(foreign);
    }

    [Fact]
    public async Task Only_a_unique_unrevoked_match_in_this_tenant_receives_activity_and_replacement()
    {
        var foreign = await AddForeignAsync("shared");
        var id = await AddAsync("shared");
        var inactiveSince = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await _db.UserSessions.Where(s => s.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastActivityAt, inactiveSince), Ct);
        (await _service.ValidateSessionAsync("shared", Ct)).ShouldBeTrue();
        (await _service.GetSessionIdByRefreshTokenAsync("shared", Ct)).ShouldBe(id);
        (await _service.ResolveRotationAsync(Owner, "shared", Ct)).ShouldBe((true, (Guid?)id));
        (await _service.ResolveRotationAsync(Peer, "shared", Ct)).Valid.ShouldBeFalse();

        await _service.UpdateSessionActivityAsync("shared", Ct);
        (await ReadAsync(id)).LastActivityAt.ShouldBeGreaterThan(inactiveSince);
        await _service.UpdateSessionRefreshTokenAsync("shared", "new", Expiry.AddDays(2), Ct);
        (await ReadAsync(id)).ExpiresAt.ShouldBe(Expiry.AddDays(2));
        (await _service.GetSessionIdByRefreshTokenAsync("shared", Ct)).ShouldBeNull();
        (await _service.GetSessionIdByRefreshTokenAsync("new", Ct)).ShouldBe(id);
        await _service.UpdateSessionRefreshTokenAsync("shared", "stale", Expiry, Ct);
        (await ReadAsync(id)).RefreshTokenHash.ShouldBe("new");

        SetTenant(Away);
        await using var other = OpenContext();
        var untouched = await other.UserSessions.SingleAsync(Ct);
        untouched.Id.ShouldBe(foreign);
        untouched.RefreshTokenHash.ShouldBe("shared");
        untouched.ExpiresAt.ShouldBe(Expiry);
    }

    [Fact]
    public async Task Ambiguous_and_revoked_matches_have_no_resolution_or_mutation()
    {
        var first = await AddAsync("duplicate");
        var second = await AddAsync("duplicate", Peer);
        var revoked = await AddAsync("revoked");
        await _service.RevokeSessionAsync(revoked, Owner, cancellationToken: Ct);
        await AddAsync("expired", expires: Now);
        (await _service.ValidateSessionAsync("expired", Ct)).ShouldBeFalse();
        (await _service.ResolveRotationAsync(Owner, "expired", Ct)).Valid.ShouldBeFalse();
        (await _service.ResolveRotationAsync(Owner, "duplicate", Ct)).SessionId.ShouldBeNull();

        var before = await _db.UserSessions.AsNoTracking().ToListAsync(Ct);
        foreach (var marker in new[] { "duplicate", "revoked" })
        {
            (await _service.ValidateSessionAsync(marker, Ct)).ShouldBeFalse();
            (await _service.GetSessionIdByRefreshTokenAsync(marker, Ct)).ShouldBeNull();
            (await _service.ResolveRotationAsync(Owner, marker, Ct)).Valid.ShouldBeFalse();
            await _service.UpdateSessionActivityAsync(marker, Ct);
            await _service.UpdateSessionRefreshTokenAsync(marker, "replacement", Expiry.AddDays(2), Ct);
        }

        foreach (var id in new[] { first, second, revoked })
        {
            var row = await ReadAsync(id);
            var original = before.Single(s => s.Id == id);
            row.LastActivityAt.ShouldBe(original.LastActivityAt);
            row.RefreshTokenHash.ShouldBe(original.RefreshTokenHash);
            row.ExpiresAt.ShouldBe(original.ExpiresAt);
        }
    }

    private static TokenResponse Issue() =>
        new(string.Empty, BoundSession.RefreshPrefix + Guid.NewGuid().ToString("N"), Expiry.AddDays(3), Now.AddMinutes(5));

    private Task<GhaylUser> ReadOwnerAsync() => _db.Users.AsNoTracking().SingleAsync(user => user.Id == Owner, Ct);

    private async Task StoreCredentialAsync(string value, DateTime expiry, CancellationToken ct)
    {
        var updated = await _db.Users.Where(user => user.Id == Owner).ExecuteUpdateAsync(set => set
            .SetProperty(user => user.RefreshToken, IdentityService.HashToken(value))
            .SetProperty(user => user.RefreshTokenExpiryTime, expiry), ct);
        updated.ShouldBe(1);
    }

    private IIdentityService AccountStore(TokenResponse issued, Action? afterWrite = null)
    {
        var store = Substitute.For<IIdentityService>();
        store.StoreRefreshTokenAsync(Owner, issued.RefreshToken, issued.RefreshTokenExpiresAt, Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                await StoreCredentialAsync(issued.RefreshToken, issued.RefreshTokenExpiresAt, call.Arg<CancellationToken>());
                afterWrite?.Invoke();
            });
        return store;
    }

    private static async Task AssertRejectedAsync(Func<Task> operation)
    {
        var error = await Should.ThrowAsync<UnauthorizedException>(operation);
        error.MessageKey.ShouldBe("Identity.SessionRevoked");
        error.ResourceSource.ShouldBe(typeof(IdentityResources));
    }

    [Fact]
    public async Task Issuance_checks_the_requested_tenant_before_binding_a_new_device_claim()
    {
        var issued = Issue();
        var store = AccountStore(issued);
        var tokens = Substitute.For<ITokenService>();
        var old = new Claim(ClaimConstants.SessionId, Guid.NewGuid().ToString("D"));
        Claim[] bound = [];
        tokens.IssueAsync(Owner, Arg.Any<IEnumerable<Claim>>(), Home, Ct).Returns(call =>
        {
            bound = call.Arg<IEnumerable<Claim>>().ToArray();
            return issued;
        });

        var error = await Should.ThrowAsync<UnauthorizedException>(() =>
            BoundSession.IssueAsync(store, tokens, _service, Owner, [old], Away, Ip, Phone, Ct));
        error.MessageKey.ShouldBe("Error.InvalidTenant");
        await tokens.DidNotReceiveWithAnyArgs().IssueAsync(default!, default!, default, Ct);

        var result = await BoundSession.IssueAsync(store, tokens, _service, Owner, [old], Home, Ip, Phone, Ct);
        result.ShouldBe(issued);
        var sessionClaim = bound.Single(c => c.Type == ClaimConstants.SessionId);
        sessionClaim.Value.ShouldNotBe(old.Value);
        var row = await ReadAsync(Guid.Parse(sessionClaim.Value));
        row.UserId.ShouldBe(Owner);
        row.RefreshTokenHash.ShouldBe(BoundSession.Fingerprint(issued.RefreshToken));
    }

    [Fact]
    public async Task Issuance_requires_a_live_account_and_verified_storage_before_committing_the_device()
    {
        var id = Guid.NewGuid();
        var issued = Issue();
        var noWrite = Substitute.For<IIdentityService>();
        await AssertRejectedAsync(() => _service.StoreIssuedAsync(noWrite, Guid.NewGuid().ToString("D"),
            Home, id, issued, Ip, Phone, Ct));
        await AssertRejectedAsync(() => _service.StoreIssuedAsync(noWrite, Owner, Home, id,
            issued with { RefreshTokenExpiresAt = Now }, Ip, Phone, Ct));
        await noWrite.DidNotReceiveWithAnyArgs().StoreRefreshTokenAsync(default!, default!, default, Ct);

        await AssertRejectedAsync(() => _service.StoreIssuedAsync(noWrite, Owner, Home, id, issued, Ip, Phone, Ct));
        (await _service.GetSessionAsync(id, Ct)).ShouldBeNull();
        _db.UserSessions.Local.ShouldBeEmpty();
        (await ReadOwnerAsync()).RefreshToken.ShouldBeNull();

        await _service.StoreIssuedAsync(AccountStore(issued), Owner, Home, id, issued, Ip, Phone, Ct);
        var saved = await ReadAsync(id);
        saved.RefreshTokenHash.ShouldBe(BoundSession.Fingerprint(issued.RefreshToken));
        saved.ExpiresAt.ShouldBe(issued.RefreshTokenExpiresAt);
        (await ReadOwnerAsync()).RefreshToken.ShouldBe(IdentityService.HashToken(issued.RefreshToken));
    }

    [Fact]
    public async Task Failed_second_write_rolls_back_to_savepoint_preserving_the_callers_transaction()
    {
        var issued = Issue();
        var id = Guid.NewGuid();
        var failure = new InvalidOperationException("Synthetic account store failure");
        var broken = AccountStore(issued, () => throw failure);
        await using var outer = await _db.Database.BeginTransactionAsync(Ct);
        var existing = await AddAsync("existing");
        var peerId = await AddAsync("peer", Peer);
        var peerRow = _db.UserSessions.Local.Single(s => s.Id == peerId);

        var thrown = await Should.ThrowAsync<InvalidOperationException>(() =>
            _service.StoreIssuedAsync(broken, Owner, Home, id, issued, Ip, Phone, Ct));
        thrown.ShouldBeSameAs(failure);
        _db.Database.CurrentTransaction.ShouldBeSameAs(outer);
        _db.UserSessions.Local.ShouldNotContain(s => s.Id == id);
        _db.UserSessions.Local.Single(s => s.Id == peerId).ShouldBeSameAs(peerRow);
        // Refreshing the account can also detach its devices. Check persisted state independently.
        (await ReadAsync(existing)).UserId.ShouldBe(Owner);
        var later = await AddAsync("later");
        await outer.CommitAsync(Ct);

        (await _service.GetSessionAsync(id, Ct)).ShouldBeNull();
        (await ReadOwnerAsync()).RefreshToken.ShouldBeNull();
        (await ReadAsync(existing)).IsRevoked.ShouldBeFalse();
        (await ReadAsync(later)).IsRevoked.ShouldBeFalse();
    }

    [Fact]
    public async Task Tenant_change_after_account_write_aborts_both_updates_and_invalidates_the_old_scope()
    {
        var id = Guid.NewGuid();
        var issued = Issue();
        var moving = AccountStore(issued, () => SetTenant(Away));
        var changed = await Should.ThrowAsync<UnauthorizedException>(() =>
            _service.StoreIssuedAsync(moving, Owner, Home, id, issued, Ip, Phone, Ct));
        changed.MessageKey.ShouldBe("Error.InvalidTenant");
        await Should.ThrowAsync<UnauthorizedException>(() => _service.GetSessionAsync(id, Ct));
        await Should.ThrowAsync<UnauthorizedException>(() => _service.CleanupExpiredSessionsAsync(Ct));

        SetTenant(Home);
        (await _service.GetSessionAsync(id, Ct)).ShouldBeNull();
        (await ReadOwnerAsync()).RefreshToken.ShouldBeNull();
        _db.ChangeTracker.HasChanges().ShouldBeFalse();
    }

    [Fact]
    public async Task Session_writes_preserve_the_callers_unsaved_changes_and_observe_cancellation()
    {
        var account = _db.Users.Local.Single(u => u.Id == Owner);
        account.UserName = "pending-edit";
        await Should.ThrowAsync<InvalidOperationException>(() => AddAsync("blocked"));
        _db.Entry(account).State.ShouldBe(EntityState.Modified);
        account.UserName.ShouldBe("pending-edit");
        (await ReadOwnerAsync()).UserName.ShouldBe("rayan");
        await _db.SaveChangesAsync(Ct);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await stop.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() =>
            _service.CreateSessionAsync(Owner, "cancelled", Ip, Phone, Expiry, stop.Token));
        (await _db.UserSessions.AnyAsync(Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task Legacy_upgrade_and_bound_rotation_change_the_account_and_same_device_together()
    {
        var legacy = Guid.NewGuid().ToString("N");
        var id = Guid.NewGuid();
        await StoreCredentialAsync(legacy, Expiry, Ct);
        var first = Issue();
        var before = await ReadOwnerAsync();
        var decision = await _service.ResolveRotationAsync(Owner, BoundSession.Fingerprint(legacy), Ct);
        decision.Valid.ShouldBeTrue();
        decision.SessionId.ShouldBeNull();

        await _service.RotateAsync(Owner, legacy, first, id, true, Ip, Phone, Ct);
        var upgraded = await ReadOwnerAsync();
        upgraded.RefreshToken.ShouldBe(IdentityService.HashToken(first.RefreshToken));
        upgraded.ConcurrencyStamp.ShouldNotBe(before.ConcurrencyStamp);
        (await ReadAsync(id)).RefreshTokenHash.ShouldBe(BoundSession.Fingerprint(first.RefreshToken));

        var next = Issue() with { RefreshTokenExpiresAt = Expiry.AddDays(5) };
        await _service.RotateAsync(Owner, first.RefreshToken, next, id, false, Ip, Phone, Ct);
        var final = await ReadOwnerAsync();
        final.RefreshToken.ShouldBe(IdentityService.HashToken(next.RefreshToken));
        final.RefreshTokenExpiryTime.ShouldBe(next.RefreshTokenExpiresAt);
        final.ConcurrencyStamp.ShouldNotBe(upgraded.ConcurrencyStamp);
        var device = await _db.UserSessions.AsNoTracking().SingleAsync(Ct);
        device.Id.ShouldBe(id);
        device.RefreshTokenHash.ShouldBe(BoundSession.Fingerprint(next.RefreshToken));
        device.ExpiresAt.ShouldBe(final.RefreshTokenExpiryTime);

        await AssertRejectedAsync(() => _service.RotateAsync(Owner, first.RefreshToken, Issue(), id, false, Ip, Phone, Ct));
        (await ReadOwnerAsync()).ConcurrencyStamp.ShouldBe(final.ConcurrencyStamp);
        (await ReadAsync(id)).RefreshTokenHash.ShouldBe(device.RefreshTokenHash);
    }

    [Fact]
    public async Task A_matching_device_alone_cannot_rotate_stale_account_data_or_upgrade_a_bound_session()
    {
        var current = Issue();
        var id = await AddAsync(BoundSession.Fingerprint(current.RefreshToken));
        var newer = Issue();
        await StoreCredentialAsync(newer.RefreshToken, Expiry, Ct);
        var next = Issue();

        await AssertRejectedAsync(() => _service.RotateAsync(Owner, current.RefreshToken, next, id, false, Ip, Phone, Ct));
        await AssertRejectedAsync(() => _service.RotateAsync(Owner, newer.RefreshToken, next, Guid.NewGuid(), true, Ip, Phone, Ct));
        await AssertRejectedAsync(() => _service.RotateAsync(Owner, current.RefreshToken, current, id, false, Ip, Phone, Ct));
        (await ReadOwnerAsync()).RefreshToken.ShouldBe(IdentityService.HashToken(newer.RefreshToken));
        (await ReadAsync(id)).RefreshTokenHash.ShouldBe(BoundSession.Fingerprint(current.RefreshToken));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Crossing_any_expiry_during_rotation_restores_the_prior_account_and_device(
        bool accountFirst, bool deviceFirst)
    {
        var deadline = Now.AddMinutes(1);
        var original = Issue();
        var id = await AddAsync(BoundSession.Fingerprint(original.RefreshToken), expires: deviceFirst ? deadline : Expiry);
        await StoreCredentialAsync(original.RefreshToken, accountFirst ? deadline : Expiry, Ct);
        var next = Issue() with { RefreshTokenExpiresAt = accountFirst || deviceFirst ? Expiry : deadline };
        var before = await ReadOwnerAsync();

        // Authorize before the write, then reach the exact deadline at the confirmation check.
        _clock.GetUtcNow().Returns(new DateTimeOffset(Now), new DateTimeOffset(deadline));
        await AssertRejectedAsync(() => _service.RotateAsync(Owner, original.RefreshToken, next, id, false, Ip, Phone, Ct));

        var after = await ReadOwnerAsync();
        after.RefreshToken.ShouldBe(before.RefreshToken);
        after.RefreshTokenExpiryTime.ShouldBe(before.RefreshTokenExpiryTime);
        after.ConcurrencyStamp.ShouldBe(before.ConcurrencyStamp);
        var device = await ReadAsync(id);
        device.RefreshTokenHash.ShouldBe(BoundSession.Fingerprint(original.RefreshToken));
        device.ExpiresAt.ShouldBe(deviceFirst ? deadline : Expiry);
        _db.UserSessions.Local.ShouldBeEmpty();
    }
}
