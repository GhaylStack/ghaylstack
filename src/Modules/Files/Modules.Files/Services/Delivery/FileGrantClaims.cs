using System.Globalization;
using System.Security.Claims;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Modules.Files.Contracts;

namespace GhaylStack.Modules.Files.Services.Delivery;

internal static class FileGrantClaims
{
    internal static FileGrantSubject? Capture(ICurrentUser user, string tenantId, DateTimeOffset limit, DateTimeOffset now)
    {
        if (!user.IsAuthenticated() || user.GetUserId() == Guid.Empty ||
            user.GetUserClaims()?.ToArray() is not { } claims ||
            !Read(claims, ClaimConstants.Tenant, out var homeTenant) || homeTenant is null ||
            !Read(claims, ClaimConstants.Expiration, out var expiration) ||
            !long.TryParse(expiration, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ||
            seconds is < 1 or > 253402300799)
        {
            return null;
        }

        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
        if (limit < expiresAt)
        {
            expiresAt = limit;
        }

        if (expiresAt <= now || !Read(claims, ClaimConstants.SessionId, out var session) ||
            !Read(claims, ClaimConstants.ActorSubject, out var actor) ||
            !Read(claims, ClaimConstants.ActorTenant, out var actorTenant) ||
            (actor is null) != (actorTenant is null))
        {
            return null;
        }

        string? grantId = null;
        if (actor is not null && (!Read(claims, "jti", out grantId) || grantId is null))
        {
            return null;
        }

        var subject = new FileGrantSubject(tenantId, user.GetUserId().ToString("D"), homeTenant, session, actor,
            actorTenant, grantId, expiresAt);
        return Matches(claims, subject) ? subject : null;
    }

    internal static bool Matches(ClaimsPrincipal? principal, FileGrantSubject subject) =>
        principal?.Identity is { IsAuthenticated: true } && Matches(principal.Claims.ToArray(), subject);

    private static bool Matches(Claim[] claims, FileGrantSubject subject) =>
        Read(claims, ClaimTypes.NameIdentifier, out var nameId) &&
        Read(claims, "sub", out var sub) && (nameId ?? sub) == subject.SubjectId &&
        (sub is null || sub == subject.SubjectId) &&
        Read(claims, ClaimConstants.Tenant, out var tenant) && tenant == subject.HomeTenantId &&
        Read(claims, ClaimConstants.SessionId, out var session) && session == subject.SessionId &&
        Read(claims, ClaimConstants.ActorSubject, out var actor) && actor == subject.ActorId &&
        Read(claims, ClaimConstants.ActorTenant, out var actorTenant) && actorTenant == subject.ActorTenantId &&
        (subject.GrantId is null || (Read(claims, "jti", out var grantId) && grantId == subject.GrantId));

    // Conflicting claims must never be treated as the absence of an optional binding.
    private static bool Read(Claim[] claims, string type, out string? value)
    {
        value = null;
        var aliases = 0;
        foreach (var claim in claims)
        {
            if (!string.Equals(claim.Type, type, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // JWT mapping can retain sub and NameIdentifier or emit the same NameIdentifier twice.
            if (value is not null && type == ClaimTypes.NameIdentifier && claim.Type == type &&
                value == claim.Value && ++aliases == 1)
            {
                continue;
            }

            if (value is not null || claim.Type != type || claim.Value.Length is 0 or > 255 ||
                claim.Value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
            {
                return false;
            }

            value = claim.Value;
        }

        return true;
    }
}
