using System.Globalization;
using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Web.Realtime;

internal sealed record RealtimeIdentity(string TenantId, string UserId)
{
    // Presence uses ordinal subjects, even when the application also accepts GUID-form subjects.
    internal string PresenceKey => string.Create(CultureInfo.InvariantCulture, $"{TenantId.Length}:{TenantId}:{UserId}");

    internal string UserGroup => RealtimeGroups.User(TenantId, UserId);

    internal static RealtimeIdentity? Resolve(ClaimsPrincipal? principal, IServiceProvider? services)
    {
        ClaimsIdentity? identity = principal?.Identities.FirstOrDefault(candidate => candidate.IsAuthenticated);
        if (identity is null)
        {
            return null;
        }

        string? user = identity.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? identity.FindFirst("sub")?.Value
            ?? identity.FindFirst("uid")?.Value;
        string? tenant = identity.FindFirst("tenant")?.Value
            ?? identity.FindFirst("tid")?.Value
            ?? identity.FindFirst("tenantId")?.Value;

        if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(tenant) ||
            (Guid.TryParse(user, out Guid parsed) && parsed == Guid.Empty))
        {
            return null;
        }

        // No request headers participate. A configured tenant resolver must agree with the ticket.
        var scope = services?.GetService<IMultiTenantContextAccessor>();
        if (scope is not null &&
            !string.Equals(tenant, scope.MultiTenantContext.TenantInfo?.Id, StringComparison.Ordinal))
        {
            return null;
        }

        return new(tenant, user);
    }
}
