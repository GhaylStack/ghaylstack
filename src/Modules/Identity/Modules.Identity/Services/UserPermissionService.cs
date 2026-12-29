using System.Security.Claims;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Caching;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Caching;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Modules.Identity.Services;

internal sealed class UserPermissionService(
    UserManager<GhaylUser> userManager,
    RoleManager<GhaylRole> roleManager,
    IdentityDbContext db,
    HybridCache cache,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
    IHttpContextAccessor httpContextAccessor,
    IServiceScopeFactory scopeFactory) : IUserPermissionService
{
    private static readonly HybridCacheEntryOptions Policy = new()
    {
        LocalCacheExpiration = TimeSpan.FromMinutes(2),
        Expiration = TimeSpan.FromHours(1),
        Flags = HybridCacheEntryFlags.DisableCompression
    };

    private static readonly string[] Tags = [CacheKeys.Tags.Permissions];

    public async Task<List<string>?> GetPermissionsAsync(string userId, CancellationToken cancellationToken)
    {
        var grants = await ReadAsync(userId, cancellationToken).ConfigureAwait(false);
        return [.. grants.Values];
    }

    public async Task<bool> HasPermissionAsync(
        string userId,
        string permission,
        CancellationToken cancellationToken = default)
    {
        var grants = await ReadAsync(userId, cancellationToken).ConfigureAwait(false);
        return grants.Contains(permission);
    }

    public async Task InvalidatePermissionCacheAsync(string userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var active = tenantAccessor.MultiTenantContext.TenantInfo?.Id;
        var home = ResolveHomeId(httpContextAccessor.HttpContext?.User, userId, active);
        if (string.IsNullOrWhiteSpace(home) || string.IsNullOrWhiteSpace(userId))
        {
            await cache.RemoveByTagAsync(CacheKeys.Tags.Permissions, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(userId))
            {
                await cache.RemoveAsync(CacheKeys.UserPermissions(userId), cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        // During an override the same subject can exist in both stores. A
        // membership edit may target the data tenant even for the actor's ID.
        var keys = new List<string>
        {
            CacheKeys.UserPermissions(home, userId),
            CacheKeys.UserPermissions(userId)
        };
        if (active is not null && !string.Equals(home, active, StringComparison.Ordinal))
        {
            keys.Add(CacheKeys.UserPermissions(active, userId));
        }

        await cache.RemoveAsync(keys, cancellationToken).ConfigureAwait(false);
    }

    private ValueTask<PermissionSet> ReadAsync(string userId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string? active = tenantAccessor.MultiTenantContext.TenantInfo?.Id;
        string? home = ResolveHomeId(httpContextAccessor.HttpContext?.User, userId, active);
        if (string.IsNullOrWhiteSpace(home) || string.IsNullOrWhiteSpace(userId))
        {
            throw new UnauthorizedException();
        }

        string key = CacheKeys.UserPermissions(home, userId);
        if (string.Equals(home, active, StringComparison.Ordinal))
        {
            return cache.GetOrCreateAsync(
                key,
                token => QueryAsync(userManager, roleManager, db, userId, home, token),
                Policy,
                Tags,
                ct);
        }

        return ReadHomeAsync(userId, home, key, ct);
    }

    internal static string? ResolveHomeId(ClaimsPrincipal? principal, string userId, string? active)
    {
        if (string.IsNullOrWhiteSpace(active) || string.IsNullOrWhiteSpace(userId))
        {
            return null;
        }

        // Both values must come from the same authenticated identity. Additional
        // identities or headers may describe a different, selected data scope.
        if (principal?.Identity is ClaimsIdentity { IsAuthenticated: true } identity
            && string.Equals(identity.FindFirst(ClaimTypes.NameIdentifier)?.Value, userId, StringComparison.Ordinal))
        {
            return identity.FindFirst("tenant")?.Value;
        }

        return active;
    }

    private async ValueTask<PermissionSet> ReadHomeAsync(string userId, string home, string key, CancellationToken ct)
    {
        // A tenant can disappear while a valid cache entry still exists.
        // Validate the signed home ID against the catalog before reading grants.
        var catalog = scopeFactory.CreateAsyncScope();
        await using var lifetime = catalog.ConfigureAwait(false);
        var store = catalog.ServiceProvider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
        var tenant = await store.GetAsync(home).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (tenant is null || !string.Equals(tenant.Id, home, StringComparison.Ordinal))
        {
            throw new UnauthorizedException();
        }

        return await cache.GetOrCreateAsync(
            key,
            token => QueryHomeAsync(userId, tenant, token),
            Policy,
            Tags,
            ct).ConfigureAwait(false);
    }

    private async ValueTask<PermissionSet> QueryHomeAsync(string userId, AppTenantInfo tenant, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var scope = scopeFactory.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var services = scope.ServiceProvider;
        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        var previous = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>().MultiTenantContext;
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            return await QueryAsync(
                services.GetRequiredService<UserManager<GhaylUser>>(),
                services.GetRequiredService<RoleManager<GhaylRole>>(),
                services.GetRequiredService<IdentityDbContext>(),
                userId,
                tenant.Id,
                ct).ConfigureAwait(false);
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }

    private static async ValueTask<PermissionSet> QueryAsync(
        UserManager<GhaylUser> users,
        RoleManager<GhaylRole> roles,
        IdentityDbContext context,
        string userId,
        string home,
        CancellationToken ct)
    {
        bool found = await users.Users.AnyAsync(
            user => user.Id == userId && EF.Property<string>(user, "TenantId") == home,
            ct).ConfigureAwait(false);
        if (!found)
        {
            throw new UnauthorizedException();
        }

        // Resolve by the Identity role key, avoiding name re-normalization and
        // preserving tenant filters on both routes to a role.
        var direct = context.UserRoles.Where(link => link.UserId == userId).Select(link => link.RoleId);
        var grouped = GroupRoleService.GroupRoleIds(context, userId);
        var eligible = roles.Roles.Where(role =>
            role.Name != null && (direct.Contains(role.Id) || grouped.Contains(role.Id)));

        var values = await (
            from claim in context.RoleClaims
            join role in eligible on claim.RoleId equals role.Id
            where claim.ClaimType == ClaimConstants.Permission && claim.ClaimValue != null
            select claim.ClaimValue)
            .Distinct()
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return values.Count == 0 ? PermissionSet.Empty : new PermissionSet([.. values]);
    }
}
