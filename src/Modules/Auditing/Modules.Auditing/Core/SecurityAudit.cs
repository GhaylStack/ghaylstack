using GhaylStack.Modules.Auditing.Contracts;

namespace GhaylStack.Modules.Auditing;

public sealed class SecurityAudit(IAuditClient audit) : ISecurityAudit
{
    private const string PasswordMethod = "Password";
    private const string ImpersonationMethod = "Impersonation";

    public ValueTask LoginSucceededAsync(
        string userId, string userName, string clientId, string ip, string userAgent, CancellationToken ct = default) =>
        EmitAsync(SecurityAction.LoginSucceeded, userId, clientId, PasswordMethod, null,
            new Dictionary<string, object?> { ["ip"] = ip, ["userAgent"] = userAgent }, AuditSeverity.Information, ct);

    public ValueTask LoginFailedAsync(
        string subjectIdOrName, string clientId, string reason, string ip, CancellationToken ct = default) =>
        EmitAsync(SecurityAction.LoginFailed, subjectIdOrName, clientId, PasswordMethod, reason,
            new Dictionary<string, object?> { ["ip"] = ip }, AuditSeverity.Warning, ct);

    public ValueTask TokenIssuedAsync(
        string userId, string userName, string clientId, string tokenFingerprint, DateTime expiresUtc, CancellationToken ct = default) =>
        EmitAsync(SecurityAction.TokenIssued, userId, clientId, PasswordMethod, null,
            new Dictionary<string, object?>
            {
                ["fingerprint"] = tokenFingerprint,
                ["expiresAt"] = expiresUtc.ToUniversalTime()
            }, AuditSeverity.Information, ct);

    public ValueTask TokenRevokedAsync(string userId, string clientId, string reason, CancellationToken ct = default) =>
        EmitAsync(SecurityAction.TokenRevoked, userId, clientId, null, reason, null, AuditSeverity.Information, ct);

    public ValueTask ImpersonationStartedAsync(
        string actorUserId, string actorTenantId, string targetUserId, string targetTenantId,
        string clientId, string ip, string userAgent, string reason, CancellationToken ct = default)
    {
        var context = ImpersonationContext(actorTenantId, targetUserId, targetTenantId);
        context["ip"] = ip;
        context["userAgent"] = userAgent;
        return EmitAsync(SecurityAction.ImpersonationStarted, actorUserId, clientId, ImpersonationMethod,
            reason, context, AuditSeverity.Warning, ct);
    }

    public ValueTask ImpersonationEndedAsync(
        string actorUserId, string actorTenantId, string targetUserId, string targetTenantId,
        string clientId, CancellationToken ct = default) =>
        EmitAsync(SecurityAction.ImpersonationEnded, actorUserId, clientId, ImpersonationMethod, null,
            ImpersonationContext(actorTenantId, targetUserId, targetTenantId), AuditSeverity.Information, ct);

    private static Dictionary<string, object?> ImpersonationContext(string actorTenant, string targetUser, string targetTenant) =>
        new(StringComparer.Ordinal)
        {
            ["actorTenant"] = actorTenant,
            ["targetUser"] = targetUser,
            ["targetTenant"] = targetTenant
        };

    private ValueTask EmitAsync(SecurityAction action, string subject, string client, string? method, string? reason,
        IReadOnlyDictionary<string, object?>? context, AuditSeverity severity, CancellationToken ct) =>
        audit.WriteSecurityAsync(action, subject, client, method, reason, context, severity, "Identity", ct);
}
