using System.Security.Claims;

namespace GhaylStack.Modules.Files.Contracts;

/// <summary>Opaque account references for a live file authorization check. Contains no access token.</summary>
public sealed record FileGrantSubject(
    string TenantId,
    string SubjectId,
    string HomeTenantId,
    string? SessionId,
    string? ActorId,
    string? ActorTenantId,
    string? GrantId,
    DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(FileGrantSubject);
}

/// <summary>Verify current account, tenant access, session or impersonation and return a fresh principal.</summary>
public interface IFileGrantIdentity
{
    Task<ClaimsPrincipal?> ValidateAsync(FileGrantSubject subject, CancellationToken cancellationToken);
}
