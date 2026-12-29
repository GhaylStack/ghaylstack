using System.Globalization;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.AspNetCore.Extensions;
using Finbuckle.MultiTenant.Stores;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Shared.Identity.Claims;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.Authorization;
using GhaylStack.Modules.Multitenancy.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Multitenancy.Services;

internal static class TenantRequestBinding
{
    private static readonly Endpoint OperatorPermission = new(null,
        new EndpointMetadataCollection(new RequiredPermissionAttribute(MultitenancyPermissions.Tenants.View)),
        "Tenant operator scope");

    public static Task PopulateCacheAsync(StoreResolveCompletedContext<AppTenantInfo> resolution)
    {
        if (resolution.TenantInfo is not { } tenant)
        {
            return Task.CompletedTask;
        }

        if (!string.Equals(tenant.Identifier, resolution.Identifier, StringComparison.Ordinal))
        {
            resolution.TenantInfo = null;
            return Task.CompletedTask;
        }

        return resolution.Store is not DistributedCacheStore<AppTenantInfo> && resolution.Context is HttpContext http
            ? TenantCache.RefreshAsync(TenantCache.Find(http.RequestServices), tenant)
            : Task.CompletedTask;
    }

    public static async Task EnforceAsync(HttpContext context, RequestDelegate next)
    {
        var services = context.RequestServices;
        var accessor = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var original = accessor.MultiTenantContext;
        var effective = original.TenantInfo;
        var support = false;

        if (TenantRequestIdentity.IsAuthenticated(context.User))
        {
            var home = TenantRequestIdentity.HomeTenant(context.User);
            if (home is null)
            {
                if (effective is not null || context.User.HasClaim(c => c.Type == ClaimConstants.Tenant))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }
            }
            else
            {
                var store = services.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
                if (effective is null || !string.Equals(home, effective.Id, StringComparison.Ordinal))
                {
                    effective = await LookupAsync(store, home, context.RequestAborted).ConfigureAwait(false);
                    if (effective is null)
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return;
                    }
                }

                if (IsRoot(home) && ReferenceEquals(original.TenantInfo, effective) &&
                    TenantRequestIdentity.Header(context) is { } target && !IsRoot(target) &&
                    await CanOperateAsync(context, effective).ConfigureAwait(false))
                {
                    var selected = await LookupAsync(store, target, context.RequestAborted).ConfigureAwait(false);
                    if (selected is not null)
                    {
                        effective = selected;
                        support = true;
                    }
                }
            }
        }

        if (!support && effective is not null && !IsRoot(effective.Id))
        {
            EnforceSubscription(context, effective);
        }

        if (ReferenceEquals(original.TenantInfo, effective) || effective is null)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        // The authorization subject is deliberately left intact. Restore both
        // the HTTP binding and the AsyncLocal context even on cancellation.
        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        try
        {
            context.SetTenantInfo(effective, resetServiceProviderScope: false);
            await next(context).ConfigureAwait(false);
        }
        finally
        {
            context.SetTenantInfo(original.TenantInfo!, resetServiceProviderScope: false);
            setter.MultiTenantContext = original;
        }
    }

    private static void EnforceSubscription(HttpContext context, AppTenantInfo tenant)
    {
        if (!tenant.IsActive)
        {
            throw new ForbiddenException().Localized<MultitenancyResources>("Multitenancy.TenantDeactivated");
        }

        var now = context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var options = context.RequestServices.GetRequiredService<IOptions<TenantBillingOptions>>().Value;
        var window = SubscriptionWindow.Observe(now, tenant.ValidUpto, options.GracePeriodDays);
        if (window.State == SubscriptionWindow.Expired)
        {
            throw new ForbiddenException().Localized<MultitenancyResources>("Multitenancy.TenantSubscriptionExpired");
        }

        if (window.State == SubscriptionWindow.InGrace)
        {
            var remaining = window.GraceDaysLeft.ToString(CultureInfo.InvariantCulture);
            context.Response.OnStarting(() =>
            {
                context.Response.Headers["X-Subscription-Grace"] = remaining;
                return Task.CompletedTask;
            });
        }
    }

    private static async Task<bool> CanOperateAsync(HttpContext context, AppTenantInfo home)
    {
        if (string.IsNullOrWhiteSpace(context.User.GetUserId()))
        {
            return false;
        }

        // Authorization can construct Identity repositories, including on
        // cache misses. Keep those home-bound instances out of RequestServices.
        context.RequestAborted.ThrowIfCancellationRequested();
        var scope = context.RequestServices.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var services = scope.ServiceProvider;
        using var lease = TenantContextLease<AppTenantInfo>.Enter(
            services.GetRequiredService<IMultiTenantContextSetter>(), home);
        services.GetService<ICurrentUserInitializer>()?.SetCurrentUser(context.User);
        if (services.GetService<IAuthorizationService>() is not { } authorization)
        {
            return false;
        }

        var decision = await authorization.AuthorizeAsync(context.User, OperatorPermission,
            PermissionConstants.RequiredPermissionPolicyName).ConfigureAwait(false);
        context.RequestAborted.ThrowIfCancellationRequested();
        return decision.Succeeded;
    }

    private static async Task<AppTenantInfo?> LookupAsync(IMultiTenantStore<AppTenantInfo> store,
        string id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var tenant = await store.GetAsync(id).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return string.Equals(tenant?.Id, id, StringComparison.Ordinal) ? tenant : null;
    }

    private static bool IsRoot(string id)
        => string.Equals(id, MultitenancyConstants.Root.Id, StringComparison.Ordinal);
}
