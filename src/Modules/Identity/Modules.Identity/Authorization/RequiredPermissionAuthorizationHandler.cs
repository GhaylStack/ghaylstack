using System.Security.Claims;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Shared.Identity.Claims;
using GhaylStack.Modules.Identity.Contracts.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace GhaylStack.Modules.Identity.Authorization;

public sealed class RequiredPermissionAuthorizationHandler : AuthorizationHandler<PermissionAuthorizationRequirement>
{
    private readonly IUserService _users;

    public RequiredPermissionAuthorizationHandler(IUserService userService)
    {
        ArgumentNullException.ThrowIfNull(userService);
        _users = userService;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionAuthorizationRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        var request = context.Resource as HttpContext;
        var endpoint = request?.GetEndpoint() ?? context.Resource as Endpoint;
        var declarations = endpoint?.Metadata.GetOrderedMetadata<IRequiredPermissionMetadata>();
        if (declarations is null || declarations.Count == 0)
        {
            context.Succeed(requirement);
            return;
        }

        if (context.User?.Identity is not ClaimsIdentity { IsAuthenticated: true } identity)
        {
            return;
        }

        var userId = context.User.GetUserId();
        if (string.IsNullOrWhiteSpace(userId) || !MatchesPrimarySubject(identity, userId))
        {
            return;
        }

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var declaration in declarations)
        {
            if (declaration.RequiredPermissions is not { Count: > 0 } permissions ||
                permissions.Any(string.IsNullOrWhiteSpace))
            {
                return;
            }

            keys.UnionWith(permissions);
        }

        var cancellationToken = request?.RequestAborted ?? CancellationToken.None;
        cancellationToken.ThrowIfCancellationRequested();
        bool granted = keys.Count switch
        {
            0 => false,
            1 => await _users.HasPermissionAsync(userId, keys.Single(), cancellationToken).ConfigureAwait(false),
            _ => await HasAllAsync(userId, keys, cancellationToken).ConfigureAwait(false)
        };

        cancellationToken.ThrowIfCancellationRequested();
        if (granted)
        {
            context.Succeed(requirement);
        }
    }

    private static bool MatchesPrimarySubject(ClaimsIdentity identity, string userId)
    {
        bool found = false;
        foreach (var claim in identity.Claims)
        {
            if (claim.Type is ClaimTypes.NameIdentifier or "sub")
            {
                if (!string.Equals(claim.Value, userId, StringComparison.Ordinal))
                {
                    return false;
                }

                found = true;
            }
        }

        return found;
    }

    private async Task<bool> HasAllAsync(string userId, HashSet<string> keys, CancellationToken cancellationToken)
    {
        // Separate checks can combine grants that never existed at the same time.
        var grants = await _users.GetPermissionsAsync(userId, cancellationToken).ConfigureAwait(false);
        if (grants is null || grants.Count < keys.Count)
        {
            return false;
        }

        // Metadata ignores duplicate spelling variants. Stored permissions require exact matches.
        var missing = new HashSet<string>(keys, StringComparer.Ordinal);
        foreach (var grant in grants)
        {
            if (string.IsNullOrWhiteSpace(grant))
            {
                return false;
            }

            missing.Remove(grant);
        }

        return missing.Count == 0;
    }
}
