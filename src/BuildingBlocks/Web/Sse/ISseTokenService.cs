namespace GhaylStack.Framework.Web.Sse;

public sealed record SsePrincipal(string UserId, string? TenantId);

public interface ISseTokenService
{
    Task<Guid> IssueAsync(string userId, string? tenantId, CancellationToken cancellationToken);

    Task<SsePrincipal?> ConsumeAsync(Guid token, CancellationToken cancellationToken);
}
