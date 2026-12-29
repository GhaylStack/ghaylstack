using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Features.v1;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using UAParser;

namespace GhaylStack.Modules.Identity.Services;

public sealed class SessionService : ISessionService
{
    private static readonly Lazy<Parser> Agents = new(() => Parser.GetDefault());
    private readonly SessionWriteScope _scope;
    private readonly IdentityDbContext _db;
    private readonly ICurrentUser _current;
    private readonly TimeProvider _time;

    public SessionService(
        IdentityDbContext db,
        ICurrentUser currentUser,
        IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
        ILogger<SessionService> logger,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _scope = new SessionWriteScope(db, multiTenantContextAccessor);
        _db = db;
        _current = currentUser;
        _time = timeProvider;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public Task<UserSessionDto> CreateSessionAsync(string userId, string refreshTokenHash, string ipAddress,
        string userAgent, DateTime expiresAt, CancellationToken cancellationToken = default) =>
        CreateSessionAsync(Guid.NewGuid(), userId, refreshTokenHash, ipAddress, userAgent, expiresAt, cancellationToken);

    public Task<UserSessionDto> CreateSessionAsync(Guid sessionId, string userId, string refreshTokenHash,
        string ipAddress, string userAgent, DateTime expiresAt, CancellationToken cancellationToken = default) =>
        _scope.WriteAsync(async (write, ct) =>
        {
            var session = NewSession(sessionId, userId, refreshTokenHash, ipAddress, userAgent, expiresAt);
            write.Add(session);
            await write.SaveAsync(ct).ConfigureAwait(false);
            return Devices(new[] { session }.AsQueryable(), Now, sessionId).Single();
        }, cancellationToken);

    private static UserSession NewSession(Guid id, string userId, string hash, string ip, string agent, DateTime expiry)
    {
        var info = Agents.Value.Parse(agent);
        return UserSession.Create(userId, hash, ip, agent, expiry, DeviceTypeClassifier.Classify(info.Device.Family),
            info.UA.Family, info.UA.Major, info.OS.Family, info.OS.Major, id);
    }

    // This projection deliberately excludes raw user agents and both token representations.
    private static IQueryable<UserSessionDto> Devices(
        IQueryable<UserSession> rows, DateTime now, Guid? current, IQueryable<GhaylUser>? accounts = null)
    {
        var devices = rows.Select(s => new { Session = s, Name = (string?)null, Email = (string?)null });
        if (accounts is not null)
        {
            devices = from s in rows
                      join account in accounts on s.UserId equals account.Id into users
                      from user in users.DefaultIfEmpty()
                      select new
                      {
                          Session = s,
                          Name = user == null ? null : user.UserName,
                          Email = user == null ? null : user.Email
                      };
        }

        return devices.Select(d => new UserSessionDto
        {
            Id = d.Session.Id,
            UserId = d.Session.UserId,
            UserName = d.Name,
            UserEmail = d.Email,
            IpAddress = d.Session.IpAddress,
            DeviceType = d.Session.DeviceType,
            Browser = d.Session.Browser,
            BrowserVersion = d.Session.BrowserVersion,
            OperatingSystem = d.Session.OperatingSystem,
            OsVersion = d.Session.OsVersion,
            CreatedAt = d.Session.CreatedAt,
            LastActivityAt = d.Session.LastActivityAt,
            ExpiresAt = d.Session.ExpiresAt,
            IsActive = !d.Session.IsRevoked && d.Session.ExpiresAt > now,
            IsCurrentSession = d.Session.Id == current
        });
    }

    private IQueryable<UserSessionDto> Directory(string tenant, bool includeInactive)
    {
        var now = Now;
        var rows = _scope.Sessions(tenant).AsNoTracking();
        if (!includeInactive)
        {
            rows = rows.Where(s => !s.IsRevoked && s.ExpiresAt > now);
        }

        return Devices(rows, now, null, _scope.Accounts(tenant).AsNoTracking());
    }

    private static IOrderedQueryable<UserSessionDto> Recent(IQueryable<UserSessionDto> rows) =>
        rows.OrderByDescending(s => s.LastActivityAt).ThenBy(s => s.Id);

    public async Task<List<UserSessionDto>> GetUserSessionsAsync(string userId, CancellationToken cancellationToken = default)
    {
        var tenant = _scope.RequireTenant(cancellationToken);
        var owner = Self(tenant, userId, SessionAction.View);
        var ids = (_current.GetUserClaims() ?? [])
            .Where(c => string.Equals(c.Type, ClaimConstants.SessionId, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Value).Take(2).ToArray();
        Guid? current = ids.Length == 1 && Guid.TryParse(ids[0], out var value) && value != Guid.Empty ? value : null;
        var now = Now;
        var sessions = _scope.Sessions(tenant).AsNoTracking()
            .Where(s => s.UserId == owner && !s.IsRevoked && s.ExpiresAt > now);
        var result = await Recent(Devices(sessions, now, current)).ToListAsync(cancellationToken).ConfigureAwait(false);
        _scope.RequireTenant(cancellationToken, tenant);
        return result;
    }

    public async Task<List<UserSessionDto>> GetUserSessionsForAdminAsync(
        string userId, CancellationToken cancellationToken = default)
    {
        var tenant = _scope.RequireTenant(cancellationToken);
        var result = await Recent(Directory(tenant, false).Where(s => s.UserId == userId))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        _scope.RequireTenant(cancellationToken, tenant);
        return result;
    }

    public async Task<(List<UserSessionDto> Items, long TotalCount)> GetTenantSessionsAsync(
        bool includeInactive, string? search, int skip, int take, CancellationToken cancellationToken = default)
    {
        var tenant = _scope.RequireTenant(cancellationToken);
        var rows = Directory(tenant, includeInactive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = "%" + search.Trim() + "%";
            if (_db.Database.IsNpgsql())
            {
                rows = rows.Where(s =>
                    EF.Functions.ILike(s.UserName!, pattern) || EF.Functions.ILike(s.UserEmail!, pattern) ||
                    EF.Functions.ILike(s.IpAddress!, pattern));
            }
            else
            {
                var lower = pattern.ToLowerInvariant();
                rows = rows.Where(s =>
                    EF.Functions.Like((s.UserName ?? "").ToLower(), lower) ||
                    EF.Functions.Like((s.UserEmail ?? "").ToLower(), lower) ||
                    EF.Functions.Like((s.IpAddress ?? "").ToLower(), lower));
            }
        }

        var total = await rows.LongCountAsync(cancellationToken).ConfigureAwait(false);
        _scope.RequireTenant(cancellationToken, tenant);
        var page = await Recent(rows).Skip(Math.Max(0, skip)).Take(take is >= 1 and <= 200 ? take : 50)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        _scope.RequireTenant(cancellationToken, tenant);
        return (page, total);
    }

    public async Task<UserSessionDto?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        var tenant = _scope.RequireTenant(cancellationToken);
        var result = await Directory(tenant, true).SingleOrDefaultAsync(s => s.Id == sessionId, cancellationToken)
            .ConfigureAwait(false);
        _scope.RequireTenant(cancellationToken, tenant);
        return result;
    }

    private enum SessionAction { View, Revoke, RevokeAll }

    private static LocalizedUnauthorizedAccessException AccessDenied(SessionAction action) => action switch
    {
        SessionAction.View => new("Cannot view sessions for another user")
        {
            MessageKey = "Identity.CannotViewOthersSessions",
            ResourceSource = typeof(IdentityResources)
        },
        SessionAction.Revoke => new("Cannot revoke session for another user")
        {
            MessageKey = "Identity.CannotRevokeOthersSession",
            ResourceSource = typeof(IdentityResources)
        },
        SessionAction.RevokeAll => new("Cannot revoke sessions for another user")
        {
            MessageKey = "Identity.CannotRevokeOthersSessions",
            ResourceSource = typeof(IdentityResources)
        },
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    private string Self(string tenant, string subject, SessionAction action, string? revokedBy = null)
    {
        var actor = AuthenticatedAccount.RequireId(_current);
        if (_current.GetTenant() != tenant)
        {
            throw SessionWriteScope.InvalidTenant();
        }

        if (!string.Equals(actor, subject, StringComparison.OrdinalIgnoreCase) ||
            (revokedBy is not null && !string.Equals(actor, revokedBy, StringComparison.OrdinalIgnoreCase)))
        {
            throw AccessDenied(action);
        }

        return actor;
    }

    public Task<bool> RevokeSessionAsync(Guid sessionId, string revokedBy, string? reason = null,
        CancellationToken cancellationToken = default) =>
        RevokeOneAsync(sessionId, revokedBy, reason ?? "User requested", true, null, null, cancellationToken);

    public Task<bool> RevokeSessionForAdminAsync(Guid sessionId, string revokedBy, string? reason = null,
        CancellationToken cancellationToken = default) =>
        RevokeOneAsync(sessionId, revokedBy, reason ?? "Admin requested", false, null, null, cancellationToken);

    internal Task<bool> RevokeOwnedSessionAsync(Guid sessionId, string owner, string actor,
        string tenant, string reason, CancellationToken ct) =>
        RevokeOneAsync(sessionId, actor, reason, false, owner, tenant, ct);

    private Task<bool> RevokeOneAsync(Guid id, string actor, string reason, bool personal,
        string? expectedOwner, string? expectedTenant, CancellationToken cancellationToken) =>
        _scope.WriteAsync(async (write, ct) =>
        {
            var session = (await write.LockAsync([id], ct).ConfigureAwait(false)).SingleOrDefault();
            if (session is null || session.IsRevoked)
            {
                return false;
            }

            if (personal)
            {
                Self(write.Tenant, session.UserId, SessionAction.Revoke, actor);
            }

            if (expectedOwner is not null &&
                (expectedOwner != session.UserId || write.Tenant != expectedTenant ||
                 actor != AuthenticatedAccount.RequireId(_current) || expectedTenant != _current.GetTenant()))
            {
                return false;
            }

            session.Revoke(actor, reason, write.Tenant);
            await write.SaveAsync(ct).ConfigureAwait(false);
            return true;
        }, cancellationToken);

    public Task<int> RevokeAllSessionsAsync(string userId, string revokedBy, Guid? exceptSessionId = null,
        string? reason = null, CancellationToken cancellationToken = default) =>
        RevokeManyAsync(userId, revokedBy, exceptSessionId,
            reason ?? "User requested logout from all devices", true, cancellationToken);

    public Task<int> RevokeAllSessionsForAdminAsync(string userId, string revokedBy, string? reason = null,
        CancellationToken cancellationToken = default) =>
        RevokeManyAsync(userId, revokedBy, null, reason ?? "Admin requested", false, cancellationToken);

    private Task<int> RevokeManyAsync(string userId, string actor, Guid? except, string reason,
        bool personal, CancellationToken cancellationToken) =>
        _scope.WriteAsync(async (write, ct) =>
        {
            var owner = personal ? Self(write.Tenant, userId, SessionAction.RevokeAll, actor) : userId;

            var ids = await write.Sessions.Where(s => s.UserId == owner && !s.IsRevoked && s.Id != except)
                .Select(s => s.Id).ToArrayAsync(ct).ConfigureAwait(false);
            var locked = await write.LockAsync(ids, ct).ConfigureAwait(false);
            var count = 0;
            foreach (var session in locked)
            {
                if (session.UserId == owner && !session.IsRevoked && session.Id != except)
                {
                    session.Revoke(actor, reason, write.Tenant);
                    count++;
                }
            }

            if (count > 0)
            {
                await write.SaveAsync(ct).ConfigureAwait(false);
            }

            return count;
        }, cancellationToken);

    private sealed record Match(Guid Id, string Owner, bool Revoked, DateTime Expiry);

    private async Task<List<Match>> MatchesAsync(string fingerprint, CancellationToken ct)
    {
        var tenant = _scope.RequireTenant(ct);
        var matches = await _scope.Sessions(tenant).AsNoTracking().Where(s => s.RefreshTokenHash == fingerprint)
            .Select(s => new Match(s.Id, s.UserId, s.IsRevoked, s.ExpiresAt))
            .Take(2).ToListAsync(ct).ConfigureAwait(false);
        _scope.RequireTenant(ct, tenant);
        return matches;
    }

    public async Task<bool> ValidateSessionAsync(string refreshTokenHash, CancellationToken cancellationToken = default)
    {
        var matches = await MatchesAsync(refreshTokenHash, cancellationToken).ConfigureAwait(false);
        return matches is [] || (matches is [{ Revoked: false } session] && session.Expiry > Now);
    }

    public async Task<Guid?> GetSessionIdByRefreshTokenAsync(
        string refreshTokenHash, CancellationToken cancellationToken = default)
    {
        var matches = await MatchesAsync(refreshTokenHash, cancellationToken).ConfigureAwait(false);
        return matches is [{ Revoked: false } session] ? session.Id : null;
    }

    public async Task<(bool Valid, Guid? SessionId)> ResolveRotationAsync(
        string userId, string fingerprint, CancellationToken ct)
    {
        var matches = await MatchesAsync(fingerprint, ct).ConfigureAwait(false);
        return matches switch
        {
            [] => (true, null),
            [var match] => (!match.Revoked && match.Expiry > Now && match.Owner == userId, match.Id),
            _ => (false, null)
        };
    }

    public Task UpdateSessionActivityAsync(string refreshTokenHash, CancellationToken cancellationToken = default) =>
        UpdateMatchAsync(refreshTokenHash, static row => row.UpdateActivity(), cancellationToken);

    public Task UpdateSessionRefreshTokenAsync(string oldRefreshTokenHash, string newRefreshTokenHash,
        DateTime newExpiresAt, CancellationToken cancellationToken = default) =>
        UpdateMatchAsync(oldRefreshTokenHash, row => row.UpdateRefreshToken(newRefreshTokenHash, newExpiresAt), cancellationToken);

    private Task<bool> UpdateMatchAsync(string fingerprint, Action<UserSession> update, CancellationToken cancellationToken) =>
        _scope.WriteAsync(async (write, ct) =>
        {
            var ids = await write.Sessions.Where(s => s.RefreshTokenHash == fingerprint)
                .Select(s => s.Id).Take(2).ToArrayAsync(ct).ConfigureAwait(false);
            if (ids.Length == 1 && await write.LockAsync(ids, ct).ConfigureAwait(false) is [{ IsRevoked: false } session] &&
                session.RefreshTokenHash == fingerprint)
            {
                update(session);
                await write.SaveAsync(ct).ConfigureAwait(false);
            }

            return true;
        }, cancellationToken);

    private static CustomException InvalidSession() =>
        new UnauthorizedException("Session revoked.").Localized<IdentityResources>("Identity.SessionRevoked");

    public Task RotateAsync(string userId, string oldToken, TokenResponse replacement, Guid sessionId,
        bool upgradeLegacy, string ipAddress, string userAgent, CancellationToken ct) =>
        _scope.WriteAsync(async (write, token) =>
        {
            if (sessionId == Guid.Empty || string.IsNullOrWhiteSpace(oldToken) ||
                string.IsNullOrWhiteSpace(replacement.RefreshToken) || oldToken == replacement.RefreshToken ||
                (upgradeLegacy && oldToken.StartsWith(BoundSession.RefreshPrefix, StringComparison.Ordinal)))
            {
                throw InvalidSession();
            }

            var previous = BoundSession.Fingerprint(oldToken);
            var next = BoundSession.Fingerprint(replacement.RefreshToken);
            var locked = await write.LockAsync([sessionId], token).ConfigureAwait(false);
            var ids = await write.Sessions.Where(s => s.RefreshTokenHash == previous)
                .Select(s => s.Id).Take(2).ToArrayAsync(token).ConfigureAwait(false);
            var session = locked.SingleOrDefault();
            var expires = replacement.RefreshTokenExpiresAt;
            var now = Now;
            if (expires <= now || (upgradeLegacy
                    ? session is not null || ids.Length != 0
                    : ids.Length != 1 || ids[0] != sessionId || session is null || session.UserId != userId ||
                      session.IsRevoked || session.ExpiresAt <= now || session.RefreshTokenHash != previous))
            {
                throw InvalidSession();
            }

            // The fingerprint never authenticates a refresh. Compare the complete account
            // credential in the same database transaction as the device update.
            var oldHash = IdentityService.HashToken(oldToken);
            var newHash = IdentityService.HashToken(replacement.RefreshToken);
            write.RefreshAccount(userId);
            var account = write.Accounts.Where(u => u.Id == userId && u.RefreshToken == oldHash &&
                u.RefreshTokenExpiryTime > now);
            var stamp = Guid.NewGuid().ToString("N");
            DateTime previousExpiry;
            if (_db.Database.IsRelational())
            {
                previousExpiry = await account.Select(u => (DateTime?)u.RefreshTokenExpiryTime)
                    .SingleOrDefaultAsync(token).ConfigureAwait(false) ?? throw InvalidSession();
                var changed = await account.Where(u => u.RefreshTokenExpiryTime == previousExpiry)
                    .ExecuteUpdateAsync(setters => setters
                    .SetProperty(u => u.RefreshToken, newHash)
                    .SetProperty(u => u.RefreshTokenExpiryTime, expires)
                    .SetProperty(u => u.ConcurrencyStamp, stamp), token).ConfigureAwait(false);
                if (changed != 1)
                {
                    throw InvalidSession();
                }
            }
            else
            {
                var user = await account.AsTracking().SingleOrDefaultAsync(token).ConfigureAwait(false) ?? throw InvalidSession();
                previousExpiry = user.RefreshTokenExpiryTime;
                user.RefreshToken = newHash;
                user.RefreshTokenExpiryTime = expires;
                user.ConcurrencyStamp = stamp;
            }

            // An account lock can take us past the original deadline.
            var confirmedAt = Now;
            if (previousExpiry <= confirmedAt || expires <= confirmedAt || session?.ExpiresAt <= confirmedAt)
            {
                throw InvalidSession();
            }

            if (session is null)
            {
                write.Add(NewSession(sessionId, userId, next, ipAddress, userAgent, expires));
            }
            else
            {
                session.UpdateRefreshToken(next, expires);
                session.UpdateActivity();
            }

            await write.SaveAsync(token).ConfigureAwait(false);
            return true;
        }, ct);

    internal string RequireTenant(string? tenant, CancellationToken ct) => _scope.RequireTenant(ct, tenant);

    internal Task StoreIssuedAsync(IIdentityService identity, string subject, string tenant, Guid id,
        TokenResponse issued, string ipAddress, string userAgent, CancellationToken cancellationToken) =>
        _scope.WriteAsync(async (write, ct) =>
        {
            _scope.RequireTenant(ct, tenant);
            var fingerprint = BoundSession.Fingerprint(issued.RefreshToken);
            var expiry = issued.RefreshTokenExpiresAt;
            var account = write.Accounts.Where(u => u.Id == subject);
            var original = await account.AsNoTracking()
                .Select(u => new { u.RefreshToken, u.RefreshTokenExpiryTime, u.ConcurrencyStamp })
                .SingleOrDefaultAsync(ct).ConfigureAwait(false);
            if (original is null || expiry <= Now)
            {
                throw InvalidSession();
            }

            write.RefreshAccount(subject);
            write.Add(NewSession(id, subject, fingerprint, ipAddress, userAgent, expiry));
            await write.SaveAsync(ct).ConfigureAwait(false);
            try
            {
                write.Check(ct);
                await identity.StoreRefreshTokenAsync(subject, issued.RefreshToken, expiry, ct).ConfigureAwait(false);
                write.Check(ct);
                var expected = IdentityService.HashToken(issued.RefreshToken);
                if (!await account.AnyAsync(u => u.RefreshToken == expected && u.RefreshTokenExpiryTime == expiry, ct)
                    .ConfigureAwait(false))
                {
                    throw InvalidSession();
                }
            }
            catch when (!_db.Database.IsRelational())
            {
                // InMemory has no rollback. Compensate only the exact writes we just made.
                write.Detach();
                var created = await write.Sessions.AsTracking()
                    .SingleOrDefaultAsync(s => s.Id == id && s.UserId == subject && s.RefreshTokenHash == fingerprint,
                        CancellationToken.None).ConfigureAwait(false);
                if (created is not null)
                {
                    _db.UserSessions.Remove(created);
                }

                var user = await account.AsTracking().SingleOrDefaultAsync(CancellationToken.None).ConfigureAwait(false);
                if (user?.RefreshToken == IdentityService.HashToken(issued.RefreshToken) && user.RefreshTokenExpiryTime == expiry)
                {
                    user.RefreshToken = original.RefreshToken;
                    user.RefreshTokenExpiryTime = original.RefreshTokenExpiryTime;
                    user.ConcurrencyStamp = original.ConcurrencyStamp;
                }

                await _db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
                throw;
            }

            return true;
        }, cancellationToken);

    public Task CleanupExpiredSessionsAsync(CancellationToken cancellationToken = default) =>
        _scope.WriteAsync(async (write, ct) =>
        {
            var cutoff = Now.AddDays(-30);
            var expired = write.Sessions.Where(s => s.ExpiresAt < cutoff);
            if (_db.Database.IsRelational())
            {
                return await expired.ExecuteDeleteAsync(ct).ConfigureAwait(false);
            }

            var ids = await expired.Select(s => s.Id).ToArrayAsync(ct).ConfigureAwait(false);
            var rows = await write.LockAsync(ids, ct).ConfigureAwait(false);
            _db.UserSessions.RemoveRange(rows.Where(s => s.ExpiresAt < cutoff));
            return await write.SaveAsync(ct).ConfigureAwait(false);
        }, cancellationToken);
}
