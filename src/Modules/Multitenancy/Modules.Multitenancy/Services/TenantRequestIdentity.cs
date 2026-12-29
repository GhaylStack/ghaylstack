using System.Security.Claims;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Modules.Multitenancy.Services;

internal static class TenantRequestIdentity
{
    // A single strategy commits to one source before looking in any store.
    // A missing signed tenant must never make a different header eligible.
    public static async Task<string?> SelectAsync(HttpContext context)
    {
        var user = context.User;
        if (!IsAuthenticated(user))
        {
            var schemes = context.RequestServices.GetService<IAuthenticationSchemeProvider>();
            if (schemes is not null && await schemes.GetDefaultAuthenticateSchemeAsync().ConfigureAwait(false) is { } scheme)
            {
                var result = await context.AuthenticateAsync(scheme.Name).ConfigureAwait(false);
                if (result.Failure is not null)
                {
                    return null;
                }

                user = result.Principal ?? user;
            }
        }

        if (IsAuthenticated(user))
        {
            return HomeTenant(user);
        }

        if (context.Request.Headers.ContainsKey("Authorization"))
        {
            return null;
        }

        return Header(context) ?? NonBlank(context.Request.Query[MultitenancyConstants.Identifier].FirstOrDefault());
    }

    private static string? NonBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    public static string? Header(HttpContext http)
        => NonBlank(http.Request.Headers[MultitenancyConstants.Identifier].FirstOrDefault());

    public static bool IsAuthenticated(ClaimsPrincipal user) => user.Identities.Any(static i => i.IsAuthenticated);

    public static string? HomeTenant(ClaimsPrincipal user)
    {
        var claims = user.Identities.Where(static i => i.IsAuthenticated)
            .SelectMany(static i => i.FindAll(ClaimConstants.Tenant))
            .Select(static c => c.Value).Distinct(StringComparer.Ordinal).Take(2).ToArray();
        return claims.Length == 1 ? NonBlank(claims[0]) : null;
    }
}
