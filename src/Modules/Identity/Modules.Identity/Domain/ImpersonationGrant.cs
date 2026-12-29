using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Identity.Domain;

public class ImpersonationGrant : IGlobalEntity
{
    private ImpersonationGrant() { }

    public Guid Id { get; private set; }
    public string Jti { get; private set; } = null!;
    public string ActorUserId { get; private set; } = null!;
    public string? ActorUserName { get; private set; }
    public string ActorTenantId { get; private set; } = null!;
    public string ImpersonatedUserId { get; private set; } = null!;
    public string? ImpersonatedUserName { get; private set; }
    public string ImpersonatedTenantId { get; private set; } = null!;
    public string Reason { get; private set; } = null!;
    public DateTime StartedAtUtc { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime? EndedAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public string? RevokedByUserId { get; private set; }
    public string? RevokedByUserName { get; private set; }
    public string? RevokeReason { get; private set; }
    public string? ClientId { get; private set; }
    public string? IpAddress { get; private set; }
    public string? UserAgent { get; private set; }

    // Expiry is evaluated against the service clock. Only explicit transitions are final here.
    public bool IsTerminal => EndedAtUtc.HasValue || IsRevoked;
    public bool IsRevoked => RevokedAtUtc.HasValue;

    public static ImpersonationGrant Create(
        Guid id,
        string jti,
        string actorUserId,
        string? actorUserName,
        string actorTenantId,
        string impersonatedUserId,
        string? impersonatedUserName,
        string impersonatedTenantId,
        string reason,
        DateTime startedAtUtc,
        DateTime expiresAtUtc,
        string? clientId = null,
        string? ipAddress = null,
        string? userAgent = null) => new()
        {
            Id = id,
            Jti = jti,
            ActorUserId = actorUserId,
            ActorUserName = actorUserName,
            ActorTenantId = actorTenantId,
            ImpersonatedUserId = impersonatedUserId,
            ImpersonatedUserName = impersonatedUserName,
            ImpersonatedTenantId = impersonatedTenantId,
            Reason = reason,
            StartedAtUtc = startedAtUtc,
            ExpiresAtUtc = expiresAtUtc,
            ClientId = clientId,
            IpAddress = ipAddress,
            UserAgent = userAgent
        };

    public void MarkEnded(DateTime endedAtUtc)
    {
        if (!IsTerminal)
        {
            EndedAtUtc = endedAtUtc;
        }
    }

    public void Revoke(DateTime revokedAtUtc, string revokedByUserId, string? revokedByUserName, string? reason)
    {
        if (IsTerminal)
        {
            return;
        }

        RevokedAtUtc = revokedAtUtc;
        RevokedByUserId = revokedByUserId;
        RevokedByUserName = revokedByUserName;
        RevokeReason = reason;
    }
}
