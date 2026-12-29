using GhaylStack.Framework.Shared.Identity.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;

namespace GhaylStack.Modules.Identity.Authorization;

public class PathAwareAuthorizationHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _standard = new();

    public Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        if (IsDocumentationPath(context.Request.Path))
        {
            var endpoint = context.GetEndpoint();
            if (endpoint is null)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return context.Response.WriteAsync("Endpoint not found.", context.RequestAborted);
            }

            // The exception is for the fallback policy only. Route and group policies still apply.
            var metadata = endpoint.Metadata;
            if (metadata.GetMetadata<IAuthorizeData>() is null &&
                metadata.GetMetadata<AuthorizationPolicy>() is null &&
                metadata.GetMetadata<IAuthorizationRequirementData>() is null &&
                metadata.GetMetadata<IAuthorizationRequirement>() is null &&
                metadata.GetMetadata<IRequiredPermissionMetadata>() is null)
            {
                return next(context);
            }
        }

        return _standard.HandleAsync(next, context, policy, authorizeResult);
    }

    private static bool IsDocumentationPath(PathString path) =>
        path.StartsWithSegments("/scalar", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/openapi", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/favicon.ico", StringComparison.OrdinalIgnoreCase);
}
