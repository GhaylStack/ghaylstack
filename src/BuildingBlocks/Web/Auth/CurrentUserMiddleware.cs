using System.Diagnostics;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Shared.Identity.Claims;
using Microsoft.AspNetCore.Http;

namespace GhaylStack.Framework.Web.Auth;

public class CurrentUserMiddleware(ICurrentUserInitializer currentUserInitializer) : IMiddleware
{
    private readonly ICurrentUserInitializer _initializer = currentUserInitializer
        ?? throw new ArgumentNullException(nameof(currentUserInitializer));

    public Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var principal = context.User;
        _initializer.SetCurrentUser(principal);
        if (principal.Identity?.IsAuthenticated is true && Activity.Current is { } trace)
        {
            AddTag(trace, "ghayl.user_id", principal.GetUserId());
            AddTag(trace, "ghayl.tenant_id", principal.GetTenant());
            AddTag(trace, "ghayl.correlation_id", context.TraceIdentifier);
        }

        return next(context);
    }

    private static void AddTag(Activity trace, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            trace.SetTag(key, value);
        }
    }
}
