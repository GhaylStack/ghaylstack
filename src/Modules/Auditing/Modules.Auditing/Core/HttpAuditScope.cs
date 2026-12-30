using System.Diagnostics;
using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.AspNetCore.Http;

namespace GhaylStack.Modules.Auditing;

/// <summary>Reads the active request and activity on demand, including during background work.</summary>
public sealed class HttpAuditScope(
    IHttpContextAccessor httpContextAccessor,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
    ICurrentUser? currentUser = null) : IAuditScope
{
    private HttpContext? RequestContext => httpContextAccessor.HttpContext;

    private ClaimsIdentity? Identity =>
        RequestContext?.User.Identities.FirstOrDefault(static identity => identity.IsAuthenticated);

    // Headers and arbitrary request items are reports from the request. They cannot
    // establish who owns the evidence when no verified tenant has been resolved.
    public string? TenantId =>
        Present(tenantAccessor.MultiTenantContext.TenantInfo?.Id)
        ?? Present(Identity?.FindFirst(CustomClaims.Tenant)?.Value)
        ?? Present(currentUser?.GetTenant());

    public string? UserId
    {
        get
        {
            var identity = Identity;
            return Present(identity?.FindFirst(ClaimTypes.NameIdentifier)?.Value)
                ?? Present(identity?.FindFirst("sub")?.Value)
                ?? CurrentUserId();
        }
    }

    public string? UserName
    {
        get
        {
            var identity = Identity;
            return Present(identity?.Name)
                ?? Present(identity?.FindFirst(ClaimTypes.Name)?.Value)
                ?? Present(identity?.FindFirst("name")?.Value)
                ?? Present(currentUser?.Name);
        }
    }

    public string? TraceId => Activity.Current?.TraceId.ToString();

    public string? SpanId => Activity.Current?.SpanId.ToString();

    public string? CorrelationId => Present(RequestContext?.TraceIdentifier) ?? Activity.Current?.RootId;

    public string? RequestId => Present(RequestContext?.TraceIdentifier) ?? Activity.Current?.Id;

    public string? Source =>
        Present(RequestContext?.GetEndpoint()?.DisplayName) ?? Activity.Current?.OperationName ?? "background";

    public AuditTag Tags => AuditTag.None;

    public IAuditScope WithTags(AuditTag tags) => this;

    public IAuditScope WithProperties(
        string? tenantId = null,
        string? userId = null,
        string? userName = null,
        string? traceId = null,
        string? spanId = null,
        string? correlationId = null,
        string? requestId = null,
        string? source = null,
        AuditTag? tags = null) => this;

    private string? CurrentUserId()
    {
        var id = currentUser?.GetUserId() ?? Guid.Empty;
        return id == Guid.Empty ? null : id.ToString("D");
    }

    private static string? Present(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
