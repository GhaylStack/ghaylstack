using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using GhaylStack.Framework.Shared.Constants;
using System.Security.Claims;
using UAParser;

namespace GhaylStack.Modules.Identity.Services;

public sealed class SessionService : ISessionService
{
    private readonly IdentityDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _multiTenantContextAccessor;
    private readonly ILogger<SessionService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly Parser _uaParser;

    public SessionService(
        IdentityDbContext db,
        ICurrentUser currentUser,
        IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
        ILogger<SessionService> logger,
        TimeProvider timeProvider)
    {
        _db = db;
        _currentUser = currentUser;
        _multiTenantContextAccessor = multiTenantContextAccessor;
        _logger = logger;
        _timeProvider = timeProvider;
        _uaParser = Parser.GetDefault();
    }

    private void EnsureValidTenant()
    {
        if (string.IsNullOrWhiteSpace(_multiTenantContextAccessor?.MultiTenantContext?.TenantInfo?.Id))
        {
            throw new UnauthorizedException("Invalid tenant").Localized("Error.InvalidTenant");
        }
    }

    public Task<UserSessionDto> CreateSessionAsync(
        string userId,
        string refreshTokenHash,
        string ipAddress,
        string userAgent,
        DateTime expiresAt,
        CancellationToken cancellationToken = default) =>
        CreateSessionAsync(Guid.NewGuid(), userId, refreshTokenHash, ipAddress, userAgent, expiresAt, cancellationToken);

    public async Task<UserSessionDto> CreateSessionAsync(
        Guid sessionId,
        string userId,
        string refreshTokenHash,
        string ipAddress,
        string userAgent,
        DateTime expiresAt,
        CancellationToken cancellationToken = default)
    {
        EnsureValidTenant();

        var clientInfo = _uaParser.Parse(userAgent);

        var session = UserSession.Create(
            userId: userId,
            refreshTokenHash: refreshTokenHash,
            ipAddress: ipAddress,
            userAgent: userAgent,
            expiresAt: expiresAt,
            deviceType: DeviceTypeClassifier.Classify(clientInfo.Device.Family),
            browser: clientInfo.UA.Family,
            browserVersion: clientInfo.UA.Major,
            operatingSystem: clientInfo.OS.Family,
            osVersion: clientInfo.OS.Major,
            sessionId: sessionId);

        _db.UserSessions.Add(session);
        await _db.SaveChangesAsync(cancellationToken);

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Created session {SessionId} for user {UserId}", session.Id, userId);
        }

        return MapToDto(session, isCurrentSession: true);
    }

    public async Task<(bool Valid, Guid? SessionId)> ResolveRotationAsync(
        string userId, string fingerprint, CancellationToken ct)
    {
        EnsureValidTenant();
        var row = await _db.UserSessions.AsNoTracking()
            .Where(s => s.RefreshTokenHash == fingerprint)
            .Select(s => new { s.Id, s.UserId, s.IsRevoked, s.ExpiresAt })
            .SingleOrDefaultAsync(ct);

        // Only a validated, pre-tracking refresh credential can be upgraded without a row.
        if (row is null) return (true, null);
        return (row.UserId == userId && !row.IsRevoked && row.ExpiresAt > _timeProvider.GetUtcNow().UtcDateTime, row.Id);
    }

    public async Task RotateAsync(string userId, string oldToken, TokenResponse replacement, Guid sessionId,
        bool upgradeLegacy, string ipAddress, string userAgent, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        EnsureValidTenant();
        var oldHash = IdentityService.HashToken(oldToken);
        var nextHash = IdentityService.HashToken(replacement.RefreshToken);
        var oldFingerprint = BoundSession.Fingerprint(oldToken);
        var nextFingerprint = BoundSession.Fingerprint(replacement.RefreshToken);
        var expires = replacement.RefreshTokenExpiresAt;

        // Consume the full credential exactly once. A concurrent rotation must not turn
        // the now-missing old fingerprint into a second, apparently legacy session.
        await _db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var consumed = await _db.Users
                .Where(u => u.Id == userId && u.RefreshToken == oldHash && u.RefreshTokenExpiryTime > now)
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.RefreshToken, nextHash)
                    .SetProperty(u => u.RefreshTokenExpiryTime, expires), ct);
            if (consumed != 1) throw InvalidSession();

            if (upgradeLegacy)
            {
                await CreateSessionAsync(sessionId, userId, nextFingerprint, ipAddress, userAgent, expires, ct);
            }
            else
            {
                var updated = await _db.UserSessions
                    .Where(s => s.Id == sessionId && s.UserId == userId && s.RefreshTokenHash == oldFingerprint
                        && !s.IsRevoked && s.ExpiresAt > now)
                    .ExecuteUpdateAsync(set => set.SetProperty(s => s.RefreshTokenHash, nextFingerprint)
                        .SetProperty(s => s.ExpiresAt, expires).SetProperty(s => s.LastActivityAt, now), ct);
                if (updated != 1) throw InvalidSession();
            }

            await tx.CommitAsync(ct);
        });
    }

    private static CustomException InvalidSession() =>
        new UnauthorizedException("Session has been revoked.").Localized<IdentityResources>("Identity.SessionRevoked");

    public async Task<List<UserSessionDto>> GetUserSessionsAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        EnsureValidTenant();

        var currentUserId = _currentUser.GetUserId().ToString();
        if (!string.Equals(userId, currentUserId, StringComparison.OrdinalIgnoreCase))
        {
            throw new LocalizedUnauthorizedAccessException("Cannot view sessions for another user")
            {
                MessageKey = "Identity.CannotViewOthersSessions",
                ResourceSource = typeof(IdentityResources),
            };
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var sessions = await _db.UserSessions
            .AsNoTracking()
            .Where(s => s.UserId == userId && !s.IsRevoked && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastActivityAt)
            .ToListAsync(cancellationToken);

        var binding = _currentUser.GetUserClaims()?.FirstOrDefault(c => c.Type == ClaimConstants.SessionId)?.Value;
        var identified = Guid.TryParse(binding, out var currentId);
        return sessions.Select(s => MapToDto(s, isCurrentSession: identified && s.Id == currentId)).ToList();
    }

    public async Task<List<UserSessionDto>> GetUserSessionsForAdminAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        EnsureValidTenant();

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var sessions = await _db.UserSessions
            .AsNoTracking()
            .Include(s => s.User)
            .Where(s => s.UserId == userId && !s.IsRevoked && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastActivityAt)
            .ToListAsync(cancellationToken);

        return sessions.Select(s => MapToDto(s, isCurrentSession: false)).ToList();
    }

    public async Task<(List<UserSessionDto> Items, long TotalCount)> GetTenantSessionsAsync(
        bool includeInactive,
        string? search,
        int skip,
        int take,
        CancellationToken cancellationToken = default)
    {
        EnsureValidTenant();

        // Cap server-side so an over-eager client can't pull a tenant's full
        // session table in one round-trip.
        if (take is < 1 or > 200) take = 50;
        if (skip < 0) skip = 0;

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var q = _db.UserSessions
            .AsNoTracking()
            .Include(s => s.User)
            .AsQueryable();

        if (!includeInactive)
        {
            q = q.Where(s => !s.IsRevoked && s.ExpiresAt > now);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            string term = search.Trim();
            q = q.Where(s =>
                (s.User != null && s.User.UserName != null && EF.Functions.ILike(s.User.UserName, $"%{term}%"))
                || (s.User != null && s.User.Email != null && EF.Functions.ILike(s.User.Email, $"%{term}%"))
                || (s.IpAddress != null && EF.Functions.ILike(s.IpAddress, $"%{term}%")));
        }

        long total = await q.LongCountAsync(cancellationToken);

        var sessions = await q
            .OrderByDescending(s => s.LastActivityAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);

        return (sessions.Select(s => MapToDto(s, isCurrentSession: false)).ToList(), total);
    }

    public async Task<UserSessionDto?> GetSessionAsync(
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        EnsureValidTenant();

        var session = await _db.UserSessions
            .AsNoTracking()
            .Include(s => s.User)
            .FirstOrDefaultAsync(s => s.Id == sessionId, cancellationToken);

        return session is null ? null : MapToDto(session, isCurrentSession: false);
    }

    public async Task<bool> RevokeSessionAsync(
        Guid sessionId,
        string revokedBy,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        EnsureValidTenant();

        var session = await _db.UserSessions
            .FirstOrDefaultAsync(s => s.Id == sessionId && !s.IsRevoked, cancellationToken);

        if (session is null)
        {
            return false;
        }

        var currentUserId = _currentUser.GetUserId().ToString();
        if (!string.Equals(session.UserId, currentUserId, StringComparison.OrdinalIgnoreCase))
        {
            throw new LocalizedUnauthorizedAccessException("Cannot revoke session for another user")
            {
                MessageKey = "Identity.CannotRevokeOthersSession",
                ResourceSource = typeof(IdentityResources),
            };
        }

        var tenantId = _multiTenantContextAccessor?.MultiTenantContext?.TenantInfo?.Id;
        session.Revoke(revokedBy, reason ?? "User requested", tenantId);

        await _db.SaveChangesAsync(cancellationToken);

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Session {SessionId} revoked by {RevokedBy}", sessionId, revokedBy);
        }

        return true;
    }

    public async Task<int> RevokeAllSessionsAsync(
        string userId,
        string revokedBy,
        Guid? exceptSessionId = null,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        EnsureValidTenant();

        var currentUserId = _currentUser.GetUserId().ToString();
        if (!string.Equals(userId, currentUserId, StringComparison.OrdinalIgnoreCase))
        {
            throw new LocalizedUnauthorizedAccessException("Cannot revoke sessions for another user")
            {
                MessageKey = "Identity.CannotRevokeOthersSessions",
                ResourceSource = typeof(IdentityResources),
            };
        }

        var query = _db.UserSessions
            .Where(s => s.UserId == userId && !s.IsRevoked);

        if (exceptSessionId.HasValue)
        {
            query = query.Where(s => s.Id != exceptSessionId.Value);
        }

        var sessions = await query.ToListAsync(cancellationToken);

        var tenantId = _multiTenantContextAccessor?.MultiTenantContext?.TenantInfo?.Id;
        foreach (var session in sessions)
        {
            session.Revoke(revokedBy, reason ?? "User requested logout from all devices", tenantId);
        }

        await _db.SaveChangesAsync(cancellationToken);

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Revoked {Count} sessions for user {UserId}", sessions.Count, userId);
        }

        return sessions.Count;
    }

    public async Task<int> RevokeAllSessionsForAdminAsync(
        string userId,
        string revokedBy,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        EnsureValidTenant();

        var sessions = await _db.UserSessions
            .Where(s => s.UserId == userId && !s.IsRevoked)
            .ToListAsync(cancellationToken);

        var tenantId = _multiTenantContextAccessor?.MultiTenantContext?.TenantInfo?.Id;
        foreach (var session in sessions)
        {
            session.Revoke(revokedBy, reason ?? "Admin requested", tenantId);
        }

        await _db.SaveChangesAsync(cancellationToken);

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Admin {AdminId} revoked {Count} sessions for user {UserId}",
                revokedBy, sessions.Count, userId);
        }

        return sessions.Count;
    }

    public async Task<bool> RevokeSessionForAdminAsync(
        Guid sessionId,
        string revokedBy,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        EnsureValidTenant();

        var session = await _db.UserSessions
            .FirstOrDefaultAsync(s => s.Id == sessionId && !s.IsRevoked, cancellationToken);

        if (session is null)
        {
            return false;
        }

        var tenantId = _multiTenantContextAccessor?.MultiTenantContext?.TenantInfo?.Id;
        session.Revoke(revokedBy, reason ?? "Admin requested", tenantId);

        await _db.SaveChangesAsync(cancellationToken);

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Admin {AdminId} revoked session {SessionId}", revokedBy, sessionId);
        }

        return true;
    }

    public async Task UpdateSessionActivityAsync(
        string refreshTokenHash,
        CancellationToken cancellationToken = default)
    {
        EnsureValidTenant();

        var session = await _db.UserSessions
            .FirstOrDefaultAsync(s => s.RefreshTokenHash == refreshTokenHash && !s.IsRevoked, cancellationToken);

        if (session is not null)
        {
            session.UpdateActivity();
            await _db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task UpdateSessionRefreshTokenAsync(
        string oldRefreshTokenHash,
        string newRefreshTokenHash,
        DateTime newExpiresAt,
        CancellationToken cancellationToken = default)
    {
        EnsureValidTenant();

        var session = await _db.UserSessions
            .FirstOrDefaultAsync(s => s.RefreshTokenHash == oldRefreshTokenHash && !s.IsRevoked, cancellationToken);

        if (session is not null)
        {
            session.UpdateRefreshToken(newRefreshTokenHash, newExpiresAt);
            await _db.SaveChangesAsync(cancellationToken);

            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Updated session {SessionId} with new refresh token", session.Id);
            }
        }
    }

    public async Task<bool> ValidateSessionAsync(
        string refreshTokenHash,
        CancellationToken cancellationToken = default)
    {
        EnsureValidTenant();

        var session = await _db.UserSessions
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.RefreshTokenHash == refreshTokenHash, cancellationToken);

        if (session is null)
        {
            return true; // No session tracking for this token (backwards compatibility)
        }

        return !session.IsRevoked && session.ExpiresAt > _timeProvider.GetUtcNow().UtcDateTime;
    }

    public async Task<Guid?> GetSessionIdByRefreshTokenAsync(
        string refreshTokenHash,
        CancellationToken cancellationToken = default)
    {
        EnsureValidTenant();

        var session = await _db.UserSessions
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.RefreshTokenHash == refreshTokenHash && !s.IsRevoked, cancellationToken);

        return session?.Id;
    }

    public async Task CleanupExpiredSessionsAsync(
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var cutoffDate = now.AddDays(-30); // Keep revoked sessions for 30 days for audit
        var deleted = await _db.UserSessions
            .Where(s => s.ExpiresAt < now && s.ExpiresAt < cutoffDate)
            .ExecuteDeleteAsync(cancellationToken);

        if (deleted > 0 && _logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("Cleaned up {Count} expired sessions", deleted);
        }
    }

    private UserSessionDto MapToDto(UserSession session, bool isCurrentSession)
    {
        return new UserSessionDto
        {
            Id = session.Id,
            UserId = session.UserId,
            UserName = session.User?.UserName,
            UserEmail = session.User?.Email,
            IpAddress = session.IpAddress,
            DeviceType = session.DeviceType,
            Browser = session.Browser,
            BrowserVersion = session.BrowserVersion,
            OperatingSystem = session.OperatingSystem,
            OsVersion = session.OsVersion,
            CreatedAt = session.CreatedAt,
            LastActivityAt = session.LastActivityAt,
            ExpiresAt = session.ExpiresAt,
            IsActive = !session.IsRevoked && session.ExpiresAt > _timeProvider.GetUtcNow().UtcDateTime,
            IsCurrentSession = isCurrentSession
        };
    }
}
// Bearer authentication precedes normal tenant resolution. Select the signed home
// tenant in a child scope before constructing its DbContext, even for a root actor
// currently impersonating someone in another tenant.
internal static class BoundSession
{
    internal const string RefreshPrefix = "s1.";

    internal static string Fingerprint(string token) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)).AsSpan(0, 8));

    internal static IEnumerable<Claim> Bind(IEnumerable<Claim> claims, Guid id) =>
        claims.Where(c => !string.Equals(c.Type, ClaimConstants.SessionId, StringComparison.OrdinalIgnoreCase))
            .Append(new Claim(ClaimConstants.SessionId, id.ToString("D")));

    internal static async Task<TokenResponse> IssueAsync(IIdentityService identity, ITokenService tokens,
        ISessionService sessions, string subject, IEnumerable<Claim> claims, string? tenant,
        string ipAddress, string userAgent, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var token = await tokens.IssueAsync(subject, Bind(claims, id), tenant, ct);
        await sessions.CreateSessionAsync(id, subject, Fingerprint(token.RefreshToken), ipAddress, userAgent,
            token.RefreshTokenExpiresAt, ct);
        await identity.StoreRefreshTokenAsync(subject, token.RefreshToken, token.RefreshTokenExpiresAt, ct);
        return token;
    }

    internal static async Task<T> InTenantAsync<T>(IServiceProvider services, string tenantId,
        Func<IServiceProvider, Task<T>> action, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var accessor = provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var setter = provider.GetRequiredService<IMultiTenantContextSetter>();
        var previous = accessor.MultiTenantContext;
        var tenant = await provider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>()
            .GetAsync(tenantId).WaitAsync(ct);
        if (tenant is null || !tenant.IsActive || !string.Equals(tenant.Id, tenantId, StringComparison.Ordinal))
        {
            throw new UnauthorizedException("Invalid tenant").Localized("Error.InvalidTenant");
        }

        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            return await action(provider);
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }

    internal static Task<bool> IsActiveAsync(IServiceProvider services, string tenantId, string subject,
        Guid id, CancellationToken ct) => InTenantAsync(services, tenantId, provider =>
        {
            var now = provider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            return provider.GetRequiredService<IdentityDbContext>().UserSessions.AsNoTracking()
                .AnyAsync(s => s.Id == id && s.UserId == subject && !s.IsRevoked && s.ExpiresAt > now, ct);
        }, ct);
}
