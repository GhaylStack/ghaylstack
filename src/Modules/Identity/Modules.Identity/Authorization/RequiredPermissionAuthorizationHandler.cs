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

        if (context.User?.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var userId = context.User.GetUserId();
        if (string.IsNullOrWhiteSpace(userId))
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
        foreach (var key in keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await _users.HasPermissionAsync(userId, key, cancellationToken).ConfigureAwait(false))
            {
                return;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        context.Succeed(requirement);
    }
}
