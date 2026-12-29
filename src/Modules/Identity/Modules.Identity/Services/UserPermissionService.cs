using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Security.Claims;
using System.Transactions;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Caching;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Modules.Identity.Services;

internal sealed class UserPermissionService : IUserPermissionService
{
    private static readonly TimeSpan EvictionTimeout = TimeSpan.FromSeconds(5);
    private readonly IdentityDbContext _db;
    private readonly HybridCache _cache;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenantAccessor;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IServiceScopeFactory _scopeFactory;

    public UserPermissionService(
        UserManager<GhaylUser> userManager,
        RoleManager<GhaylRole> roleManager,
        IdentityDbContext db,
        HybridCache cache,
        IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
        IHttpContextAccessor httpContextAccessor,
        IServiceScopeFactory scopeFactory)
    {
        // Keep the existing DI contract. Separate Identity manager reads cannot share a statement snapshot.
        _ = userManager;
        _ = roleManager;
        _db = db;
        _cache = cache;
        _tenantAccessor = tenantAccessor;
        _httpContextAccessor = httpContextAccessor;
        _scopeFactory = scopeFactory;
    }

    public async Task<List<string>?> GetPermissionsAsync(string userId, CancellationToken cancellationToken)
    {
        var permissions = await ReadAsync(userId, null, cancellationToken).ConfigureAwait(false);
        Activity.Current?.AddEvent(new ActivityEvent("identity.permissions.database.list"));
        return permissions;
    }

    public async Task<bool> HasPermissionAsync(
        string userId,
        string permission,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(permission))
        {
            return false;
        }

        var permissions = await ReadAsync(userId, permission, cancellationToken).ConfigureAwait(false);
        bool granted = permissions.Contains(permission, StringComparer.Ordinal);
        Activity.Current?.AddEvent(new ActivityEvent(granted
            ? "identity.permissions.database.granted"
            : "identity.permissions.database.denied"));
        return granted;
    }

    internal static string? ResolveHomeId(ClaimsPrincipal? principal, string userId, string? active)
    {
        if (string.IsNullOrWhiteSpace(active) || string.IsNullOrWhiteSpace(userId))
        {
            return null;
        }

        if (principal?.Identity is not ClaimsIdentity { IsAuthenticated: true } identity)
        {
            return active;
        }

        // Keep the subject and its signed home on one identity. JWT mapping may retain both aliases.
        string? subject = null;
        string? tenant = null;
        bool conflictingTenant = false;
        foreach (var claim in identity.Claims)
        {
            if (claim.Type == ClaimTypes.NameIdentifier || claim.Type == "sub")
            {
                if (string.IsNullOrWhiteSpace(claim.Value) || (subject is not null && subject != claim.Value))
                {
                    return null;
                }

                subject = claim.Value;
            }
            else if (claim.Type == ClaimConstants.Tenant)
            {
                conflictingTenant |= tenant is not null && tenant != claim.Value;
                tenant = claim.Value;
            }
        }

        if (subject != userId)
        {
            return active;
        }

        return conflictingTenant || string.IsNullOrWhiteSpace(tenant) ? null : tenant;
    }

    private async Task<List<string>> ReadAsync(string userId, string? permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var selected = _tenantAccessor.MultiTenantContext;
            var active = selected?.TenantInfo?.Id;
            var home = ResolveHomeId(_httpContextAccessor.HttpContext?.User, userId, active);
            if (home is null || selected is null)
            {
                throw new UnauthorizedException();
            }

            // A nontracking query still sees a caller's open transaction. Use a separate connection
            // whenever that transaction could expose a prior snapshot or uncommitted edits.
            if (home == active && Transaction.Current is null && _db.Database.CurrentTransaction is null &&
                (!_db.Database.IsRelational() || _db.Database.GetEnlistedTransaction() is null))
            {
                return await QueryAsync(_db, home, userId, permission, cancellationToken).ConfigureAwait(false);
            }

            using var suppressed = new TransactionScope(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled);
            var result = await ReadIsolatedAsync(selected, home, userId, permission, cancellationToken).ConfigureAwait(false);
            suppressed.Complete();
            return result;
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Activity.Current?.AddEvent(new ActivityEvent("identity.permissions.database.unverified"));
            throw new UnauthorizedException();
        }
    }

    private async Task<List<string>> ReadIsolatedAsync(
        IMultiTenantContext<AppTenantInfo> selected,
        string home,
        string userId,
        string? permission,
        CancellationToken cancellationToken)
    {
        var scope = _scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var services = scope.ServiceProvider;
            var destination = selected.TenantInfo;
            if (destination?.Id != home)
            {
                var catalog = services.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
                destination = await catalog.GetAsync(home).WaitAsync(cancellationToken).ConfigureAwait(false);
                if (destination?.Id != home)
                {
                    throw new UnauthorizedException();
                }
            }

            var setter = services.GetRequiredService<IMultiTenantContextSetter>();
            try
            {
                setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(destination);
                var reader = services.GetRequiredService<IdentityDbContext>();
                return await QueryAsync(reader, home, userId, permission, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                setter.MultiTenantContext = selected;
            }
        }
    }

    private static async Task<List<string>> QueryAsync(
        IdentityDbContext db,
        string home,
        string userId,
        string? permission,
        CancellationToken cancellationToken)
    {
        if (db.TenantInfo?.Id != home)
        {
            throw new UnauthorizedException();
        }

        var rows = ProjectGrants(db, home, userId, permission);
        var result = new List<string>();
        bool present = false;
        await foreach (var row in rows.AsAsyncEnumerable().WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (row.Id != userId || row.Tenant != home)
            {
                throw new UnauthorizedException();
            }

            present = true;
            if (row.Permission is not null)
            {
                result.Add(row.Permission);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return present ? result : throw new UnauthorizedException();
    }

    private readonly record struct GrantRow(string Id, string Tenant, string? Permission);

    private static IQueryable<GrantRow> ProjectGrants(IdentityDbContext db, string home, string userId, string? permission)
    {
        var direct = db.UserRoles.Where(link => link.UserId == userId).Select(link => link.RoleId);
        var inherited = GroupRoleService.GroupRoleIds(db, userId);
        var assigned = direct.Union(inherited);
        var grants = from claim in db.RoleClaims
                     join role in db.Roles on claim.RoleId equals role.Id
                     where assigned.Contains(role.Id) && !string.IsNullOrWhiteSpace(role.Name) &&
                           claim.ClaimType == ClaimConstants.Permission && claim.ClaimValue != null
                     select claim.ClaimValue;
        if (permission is not null)
        {
            grants = grants.Where(value => value == permission);
        }

        // A null grant is the sentinel for an existing subject without a matching permission.
        // A missing subject yields no rows. Both facts come from the same SQL statement.
        var values = grants.Distinct().DefaultIfEmpty();
        return db.Users.AsNoTracking()
            .Where(user => user.Id == userId && EF.Property<string>(user, "TenantId") == home)
            .SelectMany(_ => values, (user, value) =>
                new GrantRow(user.Id, EF.Property<string>(user, "TenantId"), value));
    }

    public async Task InvalidatePermissionCacheAsync(string userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var active = _tenantAccessor.MultiTenantContext?.TenantInfo?.Id;
        var home = ResolveHomeId(_httpContextAccessor.HttpContext?.User, userId, active);
        var keys = new HashSet<string?>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(userId))
        {
            if (!string.IsNullOrWhiteSpace(active))
            {
                keys.Add(CacheKeys.UserPermissions(active, userId));
            }

            if (home is not null)
            {
                keys.Add(CacheKeys.UserPermissions(home, userId));
            }

            keys.Add(CacheKeys.UserPermissions(userId));
        }

        if (home is null)
        {
            keys.Add(null);
        }

        // Old entries are retired for interoperability only. No access decision reads these keys.
        List<Exception>? failures = null;
        foreach (var key in keys)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(EvictionTimeout);
                var eviction = key is null
                    ? _cache.RemoveByTagAsync(CacheKeys.Tags.Permissions, timeout.Token)
                    : _cache.RemoveAsync(key, timeout.Token);
                await eviction.AsTask().WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Activity.Current?.AddEvent(new ActivityEvent("identity.permissions.cleanup.failed"));
                (failures ??= []).Add(error);
            }
        }

        if (failures is { Count: 1 })
        {
            ExceptionDispatchInfo.Capture(failures[0]).Throw();
        }

        if (failures is not null)
        {
            throw new AggregateException(failures);
        }
    }
}
