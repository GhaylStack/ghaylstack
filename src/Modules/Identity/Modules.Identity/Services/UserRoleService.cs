using System.Data;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Authorization;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GhaylStack.Modules.Identity.Services;

internal sealed class UserRoleService(
    UserManager<GhaylUser> userManager,
    RoleManager<GhaylRole> roleManager,
    IdentityDbContext db,
    IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
    ICurrentUser currentUser,
    IUserPermissionService userPermissionService) : IUserRoleService
{
    public async Task<List<UserRoleDto>> GetUserRolesAsync(string userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RoleOperation.RequireTenant(multiTenantContextAccessor, currentUser, userOperation: true);
        var user = await userManager.FindByIdAsync(userId).ConfigureAwait(false) ?? throw RoleOperation.MissingUser();
        return await ReadMembershipsAsync(user, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> AssignRolesAsync(
        string userId,
        List<UserRoleDto> userRoles,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userRoles);
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = RoleOperation.RequireTenant(multiTenantContextAccessor, currentUser, userOperation: true);
        var requested = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var choice in userRoles)
        {
            if (!string.IsNullOrWhiteSpace(choice.RoleName))
            {
                requested[choice.RoleName] = choice.Enabled;
            }
        }

        string? affected = null;
        try
        {
            var strategy = db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async token =>
            {
                // A retry must re-read the members and the administrator count together.
                var transaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null
                    ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token).ConfigureAwait(false)
                    : null;
                try
                {
                    var user = await userManager.FindByIdAsync(userId).ConfigureAwait(false) ?? throw RoleOperation.MissingUser();
                    var current = await ReadMembershipsAsync(user, token).ConfigureAwait(false);
                    var changes = current.FindAll(role => role.RoleName is not null &&
                        requested.TryGetValue(role.RoleName, out var enabled) && enabled != role.Enabled);

                    if (changes.Count > 0)
                    {
                        await CheckDemotionAsync(user, changes, tenant, token).ConfigureAwait(false);
                        affected = user.Id;
                        await ApplyAsync(user, changes, tenant, token).ConfigureAwait(false);
                    }

                    if (transaction is not null)
                    {
                        await transaction.CommitAsync(token).ConfigureAwait(false);
                    }
                }
                catch
                {
                    if (affected is not null)
                    {
                        DiscardFailedChanges(affected);
                    }

                    throw;
                }
                finally
                {
                    if (transaction is not null)
                    {
                        await transaction.DisposeAsync().ConfigureAwait(false);
                    }
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (affected is not null)
            {
                await userPermissionService.InvalidatePermissionCacheAsync(affected, CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }

        return "User Roles Updated Successfully.";
    }

    private async Task<List<UserRoleDto>> ReadMembershipsAsync(GhaylUser user, CancellationToken cancellationToken)
    {
        var direct = await userManager.GetRolesAsync(user).ConfigureAwait(false);
        var enabled = direct.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var roles = await roleManager.Roles.AsNoTracking().OrderBy(role => role.Name)
            .Select(role => new UserRoleDto
            {
                RoleId = role.Id,
                RoleName = role.Name,
                Description = role.Description
            }).ToListAsync(cancellationToken).ConfigureAwait(false);

        foreach (var role in roles)
        {
            role.Enabled = role.RoleName is not null && enabled.Contains(role.RoleName);
        }

        return roles;
    }

    private async Task CheckDemotionAsync(
        GhaylUser user,
        List<UserRoleDto> changes,
        string tenant,
        CancellationToken cancellationToken)
    {
        var admin = changes.Find(static role => role.Enabled &&
            string.Equals(role.RoleName, RoleConstants.Admin, StringComparison.OrdinalIgnoreCase));
        if (admin is null)
        {
            return;
        }

        if (Guid.TryParse(user.Id, out var id) && id == currentUser.GetUserId())
        {
            throw RoleOperation.Invalid("Administrators cannot remove their own administrator role.")
                .Localized<IdentityResources>("Identity.AdminCannotRemoveOwnRole");
        }

        if (string.Equals(tenant, MultitenancyConstants.Root.Id, StringComparison.Ordinal) &&
            string.Equals(user.Email, MultitenancyConstants.Root.EmailAddress, StringComparison.OrdinalIgnoreCase))
        {
            throw new ForbiddenException("The root recovery administrator cannot be demoted.")
                .Localized<IdentityResources>("Identity.RootAdminCannotBeDemoted");
        }

        var transaction = db.Database.CurrentTransaction;
        if (transaction is not null && transaction.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
        {
            throw new InvalidOperationException("Administrator removal requires a serializable transaction.");
        }

        if (!await db.UserRoles.AnyAsync(link => link.RoleId == admin.RoleId && link.UserId != user.Id,
            cancellationToken).ConfigureAwait(false))
        {
            throw RoleOperation.Invalid("The tenant must retain an administrator.")
                .Localized<IdentityResources>("Identity.TenantMustRetainOneAdmin");
        }
    }

    private async Task ApplyAsync(
        GhaylUser user,
        List<UserRoleDto> changes,
        string tenant,
        CancellationToken cancellationToken)
    {
        var granted = new List<string>();
        foreach (var role in changes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = role.RoleName!;
            if (role.Enabled)
            {
                RoleOperation.EnsureSucceeded(await userManager.RemoveFromRoleAsync(user, name).ConfigureAwait(false));
            }
            else
            {
                RoleOperation.EnsureSucceeded(await userManager.AddToRoleAsync(user, name).ConfigureAwait(false));
                granted.Add(name);
            }
        }

        if (granted.Count > 0)
        {
            user.RecordRolesAssigned(granted, tenant);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private void DiscardFailedChanges(string userId)
    {
        foreach (var entry in db.ChangeTracker.Entries().ToArray())
        {
            if (entry.Entity is GhaylUser user && user.Id == userId ||
                entry.Entity is IdentityUserRole<string> link && link.UserId == userId)
            {
                entry.State = EntityState.Detached;
            }
        }
    }
}
