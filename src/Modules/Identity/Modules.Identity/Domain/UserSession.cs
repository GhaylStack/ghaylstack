using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Identity.Domain.Events;

namespace GhaylStack.Modules.Identity.Domain;

public class UserSession : IHasDomainEvents
{
    // Serialize changes to this instance. Cross-request ownership and concurrency belong to the store.
    private readonly Lock _transition = new();
    private readonly List<IDomainEvent> _pending = [];

    private UserSession(string userId, string refreshTokenHash, string ipAddress, string userAgent)
    {
        UserId = userId;
        RefreshTokenHash = refreshTokenHash;
        IpAddress = ipAddress;
        UserAgent = userAgent;
    }

    public Guid Id { get; private set; }

    [JsonIgnore]
    public string UserId { get; private set; }

    [JsonIgnore]
    public GhaylUser? User { get; init; }

    [JsonIgnore]
    public string RefreshTokenHash { get; private set; }

    [JsonIgnore]
    public string? ProtectedDeviceToken { get; private set; }

    [JsonIgnore]
    public string IpAddress { get; private set; }

    [JsonIgnore]
    public string UserAgent { get; private set; }

    [JsonIgnore]
    public string? DeviceType { get; private set; }

    [JsonIgnore]
    public string? Browser { get; private set; }

    [JsonIgnore]
    public string? BrowserVersion { get; private set; }

    [JsonIgnore]
    public string? OperatingSystem { get; private set; }

    [JsonIgnore]
    public string? OsVersion { get; private set; }

    public DateTime CreatedAt { get; private set; }
    public DateTime LastActivityAt { get; private set; }
    public DateTime ExpiresAt { get; private set; }
    public bool IsRevoked { get; private set; }
    public DateTime? RevokedAt { get; private set; }

    [JsonIgnore]
    public string? RevokedBy { get; private set; }

    [JsonIgnore]
    public string? RevokedReason { get; private set; }

    [NotMapped, JsonIgnore]
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _pending.AsReadOnly();

    public void ClearDomainEvents()
    {
        lock (_transition)
        {
            _pending.Clear();
        }
    }

    public static UserSession Create(
        string userId,
        string refreshTokenHash,
        string ipAddress,
        string userAgent,
        DateTime expiresAt,
        string? deviceType = null,
        string? browser = null,
        string? browserVersion = null,
        string? operatingSystem = null,
        string? osVersion = null,
        Guid? sessionId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshTokenHash);
        ArgumentNullException.ThrowIfNull(ipAddress);
        ArgumentNullException.ThrowIfNull(userAgent);

        var now = DateTime.UtcNow;
        return new UserSession(userId, refreshTokenHash, ipAddress, userAgent)
        {
            Id = sessionId ?? Guid.NewGuid(),
            CreatedAt = now,
            LastActivityAt = now,
            ExpiresAt = expiresAt,
            DeviceType = deviceType,
            Browser = browser,
            BrowserVersion = browserVersion,
            OperatingSystem = operatingSystem,
            OsVersion = osVersion
        };
    }

    public void UpdateActivity()
    {
        lock (_transition)
        {
            if (!IsRevoked)
            {
                LastActivityAt = DateTime.UtcNow;
            }
        }
    }

    public void UpdateRefreshToken(string refreshTokenHash, DateTime expiresAt)
    {
        lock (_transition)
        {
            if (IsRevoked)
            {
                return;
            }

            ArgumentException.ThrowIfNullOrWhiteSpace(refreshTokenHash);
            RefreshTokenHash = refreshTokenHash;
            ExpiresAt = expiresAt;
            LastActivityAt = DateTime.UtcNow;
        }
    }

    public void Revoke(string? revokedBy = null, string? reason = null, string? tenantId = null)
    {
        lock (_transition)
        {
            if (IsRevoked)
            {
                return;
            }

            var revoked = SessionRevokedEvent.Create(UserId, Id, revokedBy, reason, tenantId: tenantId);
            ProtectedDeviceToken = null;
            RevokedAt = revoked.OccurredOnUtc.UtcDateTime;
            RevokedBy = revokedBy;
            RevokedReason = reason;
            IsRevoked = true;
            _pending.Add(revoked);
        }
    }
}
