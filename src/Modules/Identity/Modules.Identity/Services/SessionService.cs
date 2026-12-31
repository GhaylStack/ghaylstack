using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.Extensions.Logging;
using UAParser;

namespace GhaylStack.Modules.Identity.Services;

public sealed class SessionService : ISessionService
{
    private readonly IdentityDbContext _db;
    private readonly ICurrentUser _caller;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _selection;
    private readonly TimeProvider _clock;
    private readonly string? _databaseTenant;

    public SessionService(
        IdentityDbContext db,
        ICurrentUser currentUser,
        IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
        ILogger<SessionService> logger,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _db = db;
        _caller = currentUser;
        _selection = multiTenantContextAccessor;
        _clock = timeProvider;
        _databaseTenant = db.TenantInfo?.Id;
    }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    internal string RequireTenant(string? tenant, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var selected = _selection.MultiTenantContext.TenantInfo?.Id;
        if (string.IsNullOrWhiteSpace(selected) || selected != _databaseTenant ||
            selected != _db.TenantInfo?.Id || (tenant is not null && tenant != selected))
        {
            throw InvalidTenant();
        }

        return selected;
    }

    private static UnauthorizedException InvalidTenant() =>
        new(typeof(SharedResources), "Error.InvalidTenant", "Invalid tenant.");

    private static UnauthorizedException SessionRevoked() =>
        new(typeof(IdentityResources), "Identity.SessionRevoked", "Session revoked.");

    private IQueryable<UserSession> Devices(string tenant) =>
        _db.Set<UserSession>().AsNoTracking().Where(s => EF.Property<string>(s, "TenantId") == tenant);

    private IQueryable<ApplicationUser> Accounts(string tenant) =>
        _db.Users.AsNoTracking().Where(u => EF.Property<string>(u, "TenantId") == tenant);

    // Every write, including compensation and bulk deletion, uses the scoped context's guards.
    private Task<T> WriteAsync<T>(
        string tenant, Func<SessionWriteScope, CancellationToken, Task<T>> change, CancellationToken ct) =>
        SessionWriteScope.ExecuteAsync(_db, tenant, RequireTenant, change, ct);

    private async Task<IReadOnlyList<UserSession>> LockAsync(
        SessionWriteScope scope, string tenant, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var locked = await scope.LockAsync(ids, ct);
        RequireTenant(tenant, ct);
        foreach (var device in locked)
        {
            if (_db.Entry(device).Property<string>("TenantId").CurrentValue != tenant)
            {
                throw InvalidTenant();
            }
        }

        return locked;
    }

    private async Task SaveAsync(SessionWriteScope scope, string tenant, CancellationToken ct)
    {
        RequireTenant(tenant, ct);
        await scope.SaveAsync(ct);
        RequireTenant(tenant, ct);
    }

    public Task<UserSessionDto> CreateSessionAsync(
        string userId, string refreshTokenHash, string ipAddress, string userAgent, DateTime expiresAt,
        CancellationToken cancellationToken = default) =>
        CreateSessionAsync(Guid.NewGuid(), userId, refreshTokenHash, ipAddress, userAgent, expiresAt, cancellationToken);

    public Task<UserSessionDto> CreateSessionAsync(
        Guid sessionId, string userId, string refreshTokenHash, string ipAddress, string userAgent, DateTime expiresAt,
        CancellationToken cancellationToken = default)
    {
        var tenant = RequireTenant(null, cancellationToken);
        return WriteAsync(tenant, async (scope, ct) =>
        {
            AddDevice(tenant, sessionId, userId, refreshTokenHash, ipAddress, userAgent, expiresAt);
            await SaveAsync(scope, tenant, ct);
            var created = await Project(tenant, Now, includeAccount: false, sessionId)
                .SingleAsync(s => s.Id == sessionId, ct);
            RequireTenant(tenant, ct);
            return created;
        }, cancellationToken);
    }

    private void AddDevice(
        string tenant, Guid id, string owner, string fingerprint, string ip, string userAgent, DateTime expiresAt)
    {
        var client = Parser.GetDefault().Parse(userAgent);
        var device = UserSession.Create(id, owner, fingerprint, ip, userAgent,
            DeviceTypeClassifier.Classify(userAgent), client.UA.Family, client.UA.Major,
            client.OS.Family, client.OS.Major, expiresAt, tenant);
        var entry = _db.Set<UserSession>().Add(device);
        entry.Property<string>("TenantId").CurrentValue = tenant;
    }

    // Keep the self-service query independent of the accounts table. The shared projection
    // also prevents refresh and delivery credentials from being selected for a device list.
    private IQueryable<UserSessionDto> Project(
        string tenant, DateTime now, bool includeAccount, Guid? current = null)
    {
        var devices = Devices(tenant);
        var rows = includeAccount
            ? from device in devices
              join user in Accounts(tenant) on device.UserId equals user.Id into owners
              from owner in owners.DefaultIfEmpty()
              select new
              {
                  Device = device,
                  Name = owner == null ? null : owner.UserName,
                  Email = owner == null ? null : owner.Email
              }
            : devices.Select(device => new { Device = device, Name = (string?)null, Email = (string?)null });

        return rows.Select(row => new UserSessionDto
        {
            Id = row.Device.Id,
            UserId = row.Device.UserId,
            UserName = row.Name,
            UserEmail = row.Email,
            IpAddress = row.Device.IpAddress,
            DeviceType = row.Device.DeviceType,
            Browser = row.Device.Browser,
            BrowserVersion = row.Device.BrowserVersion,
            OperatingSystem = row.Device.OperatingSystem,
            OsVersion = row.Device.OsVersion,
            CreatedAt = row.Device.CreatedAt,
            LastActivityAt = row.Device.LastActivityAt,
            ExpiresAt = row.Device.ExpiresAt,
            IsActive = !row.Device.IsRevoked && row.Device.ExpiresAt > now,
            IsCurrentSession = current.HasValue && current == row.Device.Id
        });
    }

    private static IOrderedQueryable<UserSessionDto> Sort(IQueryable<UserSessionDto> rows) =>
        rows.OrderByDescending(s => s.LastActivityAt).ThenBy(s => s.Id);

    public Task<List<UserSessionDto>> GetUserSessionsAsync(string userId, CancellationToken cancellationToken = default)
    {
        var tenant = RequireTenant(null, cancellationToken);
        var owner = PersonalOwner(tenant, userId, PersonalAction.View);
        return ActiveDevicesAsync(tenant, owner, false, CurrentDevice(), cancellationToken);
    }

    public Task<List<UserSessionDto>> GetUserSessionsForAdminAsync(
        string userId, CancellationToken cancellationToken = default)
    {
        var tenant = RequireTenant(null, cancellationToken);
        return ActiveDevicesAsync(tenant, userId, true, null, cancellationToken);
    }

    private async Task<List<UserSessionDto>> ActiveDevicesAsync(
        string tenant, string owner, bool includeAccount, Guid? current, CancellationToken ct)
    {
        var query = Project(tenant, Now, includeAccount, current).Where(s => s.UserId == owner && s.IsActive);
        var result = await Sort(query).ToListAsync(ct);
        RequireTenant(tenant, ct);
        return result;
    }

    public async Task<(List<UserSessionDto> Items, long TotalCount)> GetTenantSessionsAsync(
        bool includeInactive, string? search, int skip, int take, CancellationToken cancellationToken = default)
    {
        var tenant = RequireTenant(null, cancellationToken);
        var query = Project(tenant, Now, includeAccount: true);
        if (!includeInactive)
        {
            query = query.Where(s => s.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = Search(query, $"%{search.Trim()}%");
        }

        var total = await query.LongCountAsync(cancellationToken);
        RequireTenant(tenant, cancellationToken);
        var page = await Sort(query).Skip(Math.Max(0, skip)).Take(take is >= 1 and <= 200 ? take : 50)
            .ToListAsync(cancellationToken);
        RequireTenant(tenant, cancellationToken);
        return (page, total);
    }

    private IQueryable<UserSessionDto> Search(IQueryable<UserSessionDto> query, string pattern)
    {
        if (_db.Database.IsNpgsql())
        {
            return query.Where(s =>
                (s.UserName != null && EF.Functions.ILike(s.UserName, pattern)) ||
                (s.UserEmail != null && EF.Functions.ILike(s.UserEmail, pattern)) ||
                EF.Functions.ILike(s.IpAddress, pattern));
        }

        var folded = pattern.ToLowerInvariant();
        return query.Where(s =>
            (s.UserName != null && EF.Functions.Like(s.UserName.ToLower(), folded)) ||
            (s.UserEmail != null && EF.Functions.Like(s.UserEmail.ToLower(), folded)) ||
            (s.IpAddress != null && EF.Functions.Like(s.IpAddress.ToLower(), folded)));
    }

    public async Task<UserSessionDto?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        var tenant = RequireTenant(null, cancellationToken);
        var result = await Project(tenant, Now, includeAccount: true)
            .SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken);
        RequireTenant(tenant, cancellationToken);
        return result;
    }

    private Guid? CurrentDevice()
    {
        Guid? current = null;
        foreach (var claim in _caller.GetUserClaims() ?? [])
        {
            if (!string.Equals(claim.Type, "sid", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (current.HasValue || !Guid.TryParse(claim.Value, out var id) || id == Guid.Empty)
            {
                return null;
            }

            current = id;
        }

        return current;
    }

    private enum PersonalAction { View, RevokeOne, RevokeMany }

    private string PersonalOwner(string tenant, string requested, PersonalAction action)
    {
        var owner = AuthenticatedAccount.RequireId(_caller).ToString("D");
        if (_caller.GetTenant() != tenant)
        {
            throw InvalidTenant();
        }

        EnsureSelf(owner, requested, action);
        return owner;
    }

    private static void EnsureSelf(string owner, string value, PersonalAction action)
    {
        if (string.Equals(owner, value, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var (key, fallback) = action switch
        {
            PersonalAction.View => ("Identity.CannotViewOthersSessions", "Cannot view sessions for another user"),
            PersonalAction.RevokeOne => ("Identity.CannotRevokeOthersSession", "Cannot revoke session for another user"),
            _ => ("Identity.CannotRevokeOthersSessions", "Cannot revoke sessions for another user")
        };
        throw new LocalizedUnauthorizedAccessException(typeof(IdentityResources), key, fallback);
    }

    public Task<bool> RevokeSessionAsync(
        Guid sessionId, string revokedBy, string? reason = null, CancellationToken cancellationToken = default)
    {
        var tenant = RequireTenant(null, cancellationToken);
        var owner = PersonalOwner(tenant, revokedBy, PersonalAction.RevokeOne);
        return RevokeOneAsync(tenant, sessionId, revokedBy, reason ?? "User requested", row =>
        {
            EnsureSelf(owner, row.UserId, PersonalAction.RevokeOne);
            return true;
        }, cancellationToken);
    }

    public Task<bool> RevokeSessionForAdminAsync(
        Guid sessionId, string revokedBy, string? reason = null, CancellationToken cancellationToken = default)
    {
        var tenant = RequireTenant(null, cancellationToken);
        return RevokeOneAsync(tenant, sessionId, revokedBy, reason ?? "Admin requested",
            static _ => true, cancellationToken);
    }

    internal Task<bool> RevokeOwnedSessionAsync(
        Guid sessionId, string owner, string actor, string tenant, string reason, CancellationToken ct)
    {
        var selected = RequireTenant(null, ct);
        bool ActorMatches() => AuthenticatedAccount.RequireId(_caller).ToString("D") == actor &&
            _caller.GetTenant() == tenant && selected == tenant;

        if (!ActorMatches())
        {
            return Task.FromResult(false);
        }

        return RevokeOneAsync(selected, sessionId, actor, reason,
            row => ActorMatches() && row.UserId == owner, ct);
    }

    private Task<bool> RevokeOneAsync(
        string tenant, Guid id, string actor, string reason, Func<UserSession, bool> authorize, CancellationToken ct) =>
        WriteAsync(tenant, async (scope, token) =>
        {
            var locked = await LockAsync(scope, tenant, [id], token);
            var row = locked.SingleOrDefault(s => s.Id == id);
            if (row is null || row.IsRevoked || !authorize(row))
            {
                return false;
            }

            row.Revoke(actor, reason, tenant);
            await SaveAsync(scope, tenant, token);
            return true;
        }, ct);

    public Task<int> RevokeAllSessionsAsync(
        string userId, string revokedBy, Guid? exceptSessionId = null, string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var tenant = RequireTenant(null, cancellationToken);
        var owner = PersonalOwner(tenant, userId, PersonalAction.RevokeMany);
        EnsureSelf(owner, revokedBy, PersonalAction.RevokeMany);
        return RevokeManyAsync(tenant, owner, revokedBy, exceptSessionId,
            reason ?? "User requested logout from all devices", cancellationToken);
    }

    public Task<int> RevokeAllSessionsForAdminAsync(
        string userId, string revokedBy, string? reason = null, CancellationToken cancellationToken = default)
    {
        var tenant = RequireTenant(null, cancellationToken);
        return RevokeManyAsync(tenant, userId, revokedBy, null, reason ?? "Admin requested", cancellationToken);
    }

    private Task<int> RevokeManyAsync(
        string tenant, string owner, string actor, Guid? except, string reason, CancellationToken ct) =>
        WriteAsync(tenant, async (scope, token) =>
        {
            var candidates = await Devices(tenant)
                .Where(s => s.UserId == owner && !s.IsRevoked && (!except.HasValue || s.Id != except))
                .OrderBy(s => s.Id).Select(s => s.Id).ToArrayAsync(token);
            RequireTenant(tenant, token);
            if (candidates.Length == 0)
            {
                return 0;
            }

            var locked = await LockAsync(scope, tenant, candidates, token);
            var count = 0;
            foreach (var row in locked)
            {
                if (row.UserId == owner && row.Id != except && !row.IsRevoked)
                {
                    row.Revoke(actor, reason, tenant);
                    count++;
                }
            }

            if (count != 0)
            {
                await SaveAsync(scope, tenant, token);
            }

            return count;
        }, ct);

    private readonly record struct Candidate(Guid Id, string Owner, bool Revoked, DateTime Deadline);

    private async Task<Candidate[]> MatchAsync(string tenant, string fingerprint, CancellationToken ct)
    {
        var matches = await Devices(tenant).Where(s => s.RefreshTokenHash == fingerprint)
            .Select(s => new Candidate(s.Id, s.UserId, s.IsRevoked, s.ExpiresAt)).Take(2).ToArrayAsync(ct);
        RequireTenant(tenant, ct);
        return matches;
    }

    public async Task<bool> ValidateSessionAsync(
        string refreshTokenHash, CancellationToken cancellationToken = default)
    {
        var tenant = RequireTenant(null, cancellationToken);
        var found = await MatchAsync(tenant, refreshTokenHash, cancellationToken);
        return found is [] || (found is [{ Revoked: false } row] && row.Deadline > Now);
    }

    public async Task<Guid?> GetSessionIdByRefreshTokenAsync(
        string refreshTokenHash, CancellationToken cancellationToken = default)
    {
        var tenant = RequireTenant(null, cancellationToken);
        var found = await MatchAsync(tenant, refreshTokenHash, cancellationToken);
        return found is [{ Revoked: false } row] ? row.Id : null;
    }

    public async Task<(bool Valid, Guid? SessionId)> ResolveRotationAsync(
        string userId, string fingerprint, CancellationToken ct)
    {
        var tenant = RequireTenant(null, ct);
        var found = await MatchAsync(tenant, fingerprint, ct);
        return found switch
        {
            [] => (true, null),
            [var row] => (row.Owner == userId && !row.Revoked && row.Deadline > Now, row.Id),
            _ => (false, null)
        };
    }

    public Task UpdateSessionActivityAsync(string refreshTokenHash, CancellationToken cancellationToken = default) =>
        MaintainAsync(refreshTokenHash, static row => row.UpdateActivity(), cancellationToken);

    public Task UpdateSessionRefreshTokenAsync(
        string oldRefreshTokenHash, string newRefreshTokenHash, DateTime newExpiresAt,
        CancellationToken cancellationToken = default) =>
        MaintainAsync(oldRefreshTokenHash, row => row.UpdateRefreshToken(newRefreshTokenHash, newExpiresAt),
            cancellationToken);

    private Task MaintainAsync(string fingerprint, Action<UserSession> apply, CancellationToken ct)
    {
        var tenant = RequireTenant(null, ct);
        return WriteAsync(tenant, async (scope, token) =>
        {
            var candidates = await MatchAsync(tenant, fingerprint, token);
            if (candidates is not [var candidate])
            {
                return false;
            }

            var locked = await LockAsync(scope, tenant, [candidate.Id], token);
            var row = locked.SingleOrDefault(s => s.Id == candidate.Id);
            if (row is null || row.IsRevoked || row.RefreshTokenHash != fingerprint)
            {
                return false;
            }

            var current = await MatchAsync(tenant, fingerprint, token);
            if (current is not [{ Revoked: false } match] || match.Id != row.Id)
            {
                return false;
            }

            apply(row);
            await SaveAsync(scope, tenant, token);
            return true;
        }, ct);
    }

    public Task CleanupExpiredSessionsAsync(CancellationToken cancellationToken = default)
    {
        var tenant = RequireTenant(null, cancellationToken);
        var cutoff = Now.AddDays(-30);
        return WriteAsync(tenant, async (scope, ct) =>
        {
            var expired = Devices(tenant).Where(s => s.ExpiresAt < cutoff);
            if (_db.Database.IsRelational())
            {
                RequireTenant(tenant, ct);
                var deleted = await expired.ExecuteDeleteAsync(ct);
                RequireTenant(tenant, ct);
                return deleted;
            }

            var ids = await expired.OrderBy(s => s.Id).Select(s => s.Id).ToArrayAsync(ct);
            RequireTenant(tenant, ct);
            if (ids.Length == 0)
            {
                return 0;
            }

            var locked = await LockAsync(scope, tenant, ids, ct);
            var removable = locked.Where(s => s.ExpiresAt < cutoff).ToArray();
            if (removable.Length > 0)
            {
                _db.RemoveRange(removable);
                await SaveAsync(scope, tenant, ct);
            }

            return removable.Length;
        }, cancellationToken);
    }

    public async Task RotateAsync(
        string userId, string oldToken, TokenResponse replacement, Guid sessionId, bool upgradeLegacy,
        string ipAddress, string userAgent, CancellationToken ct)
    {
        var tenant = RequireTenant(null, ct);
        if (sessionId == Guid.Empty || string.IsNullOrWhiteSpace(oldToken) ||
            replacement is null || string.IsNullOrWhiteSpace(replacement.RefreshToken) ||
            oldToken == replacement.RefreshToken || replacement.RefreshTokenExpiryTime <= Now ||
            (upgradeLegacy && oldToken.StartsWith(BoundSession.RefreshPrefix, StringComparison.Ordinal)))
        {
            throw SessionRevoked();
        }

        var previousFingerprint = BoundSession.Fingerprint(oldToken);
        var nextFingerprint = BoundSession.Fingerprint(replacement.RefreshToken);
        var previousHash = IdentityService.HashToken(oldToken);
        var nextHash = IdentityService.HashToken(replacement.RefreshToken);
        var deadline = replacement.RefreshTokenExpiryTime;
        try
        {
            await WriteAsync(tenant, async (scope, token) =>
            {
                var device = await RotationDeviceAsync(
                    scope, tenant, sessionId, userId, previousFingerprint, upgradeLegacy, token);
                await SwapCredentialAsync(tenant, userId, previousHash, nextHash, deadline, device, token);
                if (device is null)
                {
                    AddDevice(tenant, sessionId, userId, nextFingerprint, ipAddress, userAgent, deadline);
                }
                else
                {
                    device.UpdateRefreshToken(nextFingerprint, deadline);
                }

                await SaveAsync(scope, tenant, token);
                return true;
            }, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            ct.ThrowIfCancellationRequested();
            throw SessionRevoked();
        }
    }

    private async Task<UserSession?> RotationDeviceAsync(
        SessionWriteScope scope, string tenant, Guid id, string owner, string fingerprint,
        bool upgrade, CancellationToken ct)
    {
        var locked = await LockAsync(scope, tenant, [id], ct);
        var matches = await MatchAsync(tenant, fingerprint, ct);
        if (upgrade)
        {
            if (locked.Count != 0 || matches.Length != 0)
            {
                throw SessionRevoked();
            }

            return null;
        }

        if (matches is not [var prior] || prior.Id != id || prior.Owner != owner || prior.Revoked ||
            locked is not [var row] || row.Id != id || row.UserId != owner || row.IsRevoked ||
            row.RefreshTokenHash != fingerprint || row.ExpiresAt <= Now)
        {
            throw SessionRevoked();
        }

        return row;
    }

    private async Task SwapCredentialAsync(
        string tenant, string subject, string oldHash, string newHash, DateTime newDeadline,
        UserSession? device, CancellationToken ct)
    {
        var account = await TrackAccountAsync(tenant, subject, ct) ?? throw SessionRevoked();
        DateTime? observed = account.Entity.RefreshTokenExpiryTime;
        var now = Now;
        if (account.Entity.RefreshToken != oldHash || observed is null || observed.Value <= now ||
            newDeadline <= now || (device is not null && device.ExpiresAt <= now))
        {
            throw SessionRevoked();
        }

        var stamp = Guid.NewGuid().ToString("D");
        var relational = _db.Database.IsRelational();
        if (relational)
        {
            var changed = await Accounts(tenant)
                .Where(u => u.Id == subject && u.RefreshToken == oldHash &&
                    u.RefreshTokenExpiryTime == observed.Value && u.RefreshTokenExpiryTime > now)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(u => u.RefreshToken, newHash)
                    .SetProperty(u => u.RefreshTokenExpiryTime, newDeadline)
                    .SetProperty(u => u.ConcurrencyStamp, stamp), ct);
            RequireTenant(tenant, ct);
            if (changed != 1)
            {
                throw SessionRevoked();
            }

            // ExecuteUpdate bypasses tracking. Keep the scoped instance in sync with the provider's
            // stored timestamp precision without issuing a second account update.
            _ = await TrackAccountAsync(tenant, subject, ct) ?? throw SessionRevoked();
        }

        // Account contention can consume the remaining lifetime of either credential or the device.
        var acquired = Now;
        if (observed.Value <= acquired || newDeadline <= acquired ||
            (device is not null && device.ExpiresAt <= acquired))
        {
            throw SessionRevoked();
        }

        if (!relational)
        {
            account.Entity.RefreshToken = newHash;
            account.Entity.RefreshTokenExpiryTime = newDeadline;
            account.Entity.ConcurrencyStamp = stamp;
        }
    }

    private async Task<EntityEntry<ApplicationUser>?> TrackAccountAsync(
        string tenant, string subject, CancellationToken ct)
    {
        var snapshot = await Accounts(tenant).SingleOrDefaultAsync(user => user.Id == subject, ct);
        RequireTenant(tenant, ct);
        if (snapshot is null || snapshot.Id != subject)
        {
            return null;
        }

        var existing = _db.Users.Local.SingleOrDefault(user => user.Id == subject);
        var entry = existing is null ? _db.Users.Attach(snapshot) : _db.Entry(existing);
        var mappedTenant = entry.Property<string>("TenantId");
        if (existing is not null && mappedTenant.CurrentValue != tenant)
        {
            throw InvalidTenant();
        }

        if (existing is not null)
        {
            entry.CurrentValues.SetValues(snapshot);
            entry.OriginalValues.SetValues(snapshot);
        }

        // A shadow property is not copied when an untracked CLR object is attached.
        mappedTenant.OriginalValue = tenant;
        mappedTenant.CurrentValue = tenant;
        entry.State = EntityState.Unchanged;
        return entry;
    }

    internal async Task StoreIssuedAsync(
        IIdentityService identity, string subject, string tenant, Guid id, TokenResponse issued,
        string ipAddress, string userAgent, CancellationToken cancellationToken)
    {
        RequireTenant(tenant, cancellationToken);
        if (issued is null || string.IsNullOrWhiteSpace(issued.RefreshToken) || issued.RefreshTokenExpiryTime <= Now)
        {
            throw SessionRevoked();
        }

        var refresh = issued.RefreshToken;
        var deadline = issued.RefreshTokenExpiryTime;
        var fingerprint = BoundSession.Fingerprint(refresh);
        var hash = IdentityService.HashToken(refresh);
        var recoverable = !_db.Database.IsRelational();
        PreviousCredential? former = null;
        var saved = false;
        try
        {
            await WriteAsync(tenant, async (scope, ct) =>
            {
                var account = await TrackAccountAsync(tenant, subject, ct) ?? throw SessionRevoked();
                if (deadline <= Now)
                {
                    throw SessionRevoked();
                }

                if (recoverable)
                {
                    former = new PreviousCredential(account.Entity);
                }

                AddDevice(tenant, id, subject, fingerprint, ipAddress, userAgent, deadline);
                RequireTenant(tenant, ct);
                await scope.SaveAsync(ct);
                saved = true;
                RequireTenant(tenant, ct);
                await identity.UpdateRefreshTokenAsync(subject, refresh, deadline, ct);
                RequireTenant(tenant, ct);
                var persisted = await Accounts(tenant).AnyAsync(u => u.Id == subject &&
                    u.RefreshToken == hash && u.RefreshTokenExpiryTime == deadline, ct);
                RequireTenant(tenant, ct);
                if (!persisted || deadline <= Now)
                {
                    throw SessionRevoked();
                }

                return true;
            }, cancellationToken);
        }
        catch when (recoverable && saved && former is { } previous)
        {
            try
            {
                await RecoverIssuanceAsync(tenant, id, subject, fingerprint, hash, deadline, previous);
            }
            catch (Exception)
            {
                // Recovery is best effort on stores without rollback. Preserve the issuance failure.
            }

            throw;
        }
    }

    private sealed class PreviousCredential(ApplicationUser user)
    {
        private readonly string? _hash = user.RefreshToken;
        private readonly DateTime? _expiry = user.RefreshTokenExpiryTime;
        private readonly string? _stamp = user.ConcurrencyStamp;

        internal void Restore(PropertyValues current)
        {
            current[nameof(ApplicationUser.RefreshToken)] = _hash;
            current[nameof(ApplicationUser.RefreshTokenExpiryTime)] = _expiry;
            current[nameof(ApplicationUser.ConcurrencyStamp)] = _stamp;
        }
    }

    private Task RecoverIssuanceAsync(
        string tenant, Guid id, string owner, string fingerprint, string hash, DateTime deadline, PreviousCredential former) =>
        WriteAsync(tenant, async (scope, ct) =>
        {
            var locked = await LockAsync(scope, tenant, [id], ct);
            var device = locked.SingleOrDefault(s =>
                s.Id == id && s.UserId == owner && s.RefreshTokenHash == fingerprint);
            var account = await TrackAccountAsync(tenant, owner, ct);
            var restore = account is not null && account.Entity.RefreshToken == hash &&
                account.Entity.RefreshTokenExpiryTime == deadline;
            if (device is not null)
            {
                _db.Remove(device);
            }

            if (restore)
            {
                former.Restore(account!.CurrentValues);
            }

            if (restore || device is not null)
            {
                await SaveAsync(scope, tenant, ct);
            }

            return true;
        }, CancellationToken.None);
}
