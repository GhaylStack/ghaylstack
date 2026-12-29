using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Caching;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Identity.Authorization;

public sealed partial class RolePermissionSyncer(
    IdentityDbContext context,
    RoleManager<GhaylRole> roleManager,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
    HybridCache cache,
    TimeProvider timeProvider,
    IOptions<PermissionSyncOptions> options,
    ILogger<RolePermissionSyncer> logger)
{
    public async Task SyncAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenantId = tenantAccessor.MultiTenantContext?.TenantInfo?.Id;
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            MissingTenant(logger);
            return;
        }

        var root = string.Equals(tenantId, MultitenancyConstants.Root.Id, StringComparison.Ordinal);
        var admin = PermissionConstants.Admin;
        if (root)
        {
            admin = [.. admin, .. PermissionConstants.Root];
        }

        int count = 0;
        try
        {
            count = await SyncRoleAsync(RoleConstants.Basic, PermissionConstants.Basic, cancellationToken).ConfigureAwait(false);
            count += await SyncRoleAsync(RoleConstants.Admin, admin, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // The first role may already have committed when the second role fails or is canceled.
            if (count > 0)
            {
                await cache.RemoveByTagAsync(CacheKeys.Tags.Permissions, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    internal async Task<int> SyncRoleAsync(
        string roleName,
        IReadOnlyList<GhaylPermission> targetPermissions,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = tenantAccessor.MultiTenantContext?.TenantInfo?.Id;
        // SyncAsync chooses the built-ins. An explicit request may name any role in this tenant.
        if (string.IsNullOrWhiteSpace(tenant) || string.IsNullOrWhiteSpace(roleName))
        {
            return 0;
        }

        var role = await roleManager.FindByNameAsync(roleName).ConfigureAwait(false);
        if (role is null)
        {
            MissingRole(logger, roleName);
            return 0;
        }

        var root = string.Equals(tenant, MultitenancyConstants.Root.Id, StringComparison.Ordinal);
        var desired = targetPermissions.Where(permission => root || !permission.IsRoot)
            .Select(static p => p.Name).ToArray();
        var revoke = options.Value.RemoveRevoked && desired.Length != 0;
        var claims = await context.RoleClaims
            .Where(c => c.RoleId == role.Id && c.ClaimType == ClaimConstants.Permission)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var changes = RolePermissionChanges.Compare(role.Id, claims, desired, revoke);
        if (changes.Skipped != 0)
        {
            Retained(logger, roleName, changes.Skipped);
        }

        if (changes.Count == 0)
        {
            return 0;
        }

        try
        {
            await changes.SaveAsync(context, role.Id, nameof(RolePermissionSyncer),
                timeProvider.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException error) when (IsConcurrentChange(error, changes, role.Id))
        {
            // SaveAsync has detached this batch. Preserve the competing writer's result in full.
            cancellationToken.ThrowIfCancellationRequested();
            ConcurrentChange(logger, roleName);
            return 0;
        }

        Applied(logger, roleName, changes.Added.Count, changes.Removed.Count);
        return changes.Count;
    }

    private static bool IsConcurrentChange(DbUpdateException error, RolePermissionChanges changes, string roleId)
    {
        if (error is DbUpdateConcurrencyException)
        {
            return changes.Removed.Count != 0 && error.Entries.Count > 0 && error.Entries.All(
                entry => entry.Entity is GhaylRoleClaim claim && changes.Removed.Contains(claim));
        }

        if (changes.Added.Count == 0 || !RoleClaimUniqueness.IsDuplicateRoleClaim(error))
        {
            return false;
        }

        // Some providers report only the constraint. When row details are available, reject
        // conflicts belonging to other tracked work in this tenant scope.
        return error.Entries.Count == 0 || error.Entries.Any(entry => entry.Entity is GhaylRoleClaim claim &&
            claim.RoleId == roleId && claim.ClaimType == ClaimConstants.Permission && claim.ClaimValue is not null &&
            changes.Added.Contains(claim.ClaimValue, StringComparer.Ordinal));
    }

    [LoggerMessage(1, LogLevel.Warning, "Role permission synchronization requires an active tenant.")]
    private static partial void MissingTenant(ILogger logger);

    [LoggerMessage(2, LogLevel.Debug, "Role {Role} has not been seeded.")]
    private static partial void MissingRole(ILogger logger, string role);

    [LoggerMessage(3, LogLevel.Information, "Retained {Count} claims during add-only synchronization of {Role}.")]
    private static partial void Retained(ILogger logger, string role, int count);

    [LoggerMessage(4, LogLevel.Information, "Synchronized {Role}. Added {Added} permissions and revoked {Removed}.")]
    private static partial void Applied(ILogger logger, string role, int added, int removed);

    [LoggerMessage(5, LogLevel.Debug, "Another worker changed permissions for {Role}. Abandoned this batch.")]
    private static partial void ConcurrentChange(ILogger logger, string role);
}
