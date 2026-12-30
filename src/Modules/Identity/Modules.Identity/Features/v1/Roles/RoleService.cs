using System.Linq.Expressions;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Authorization;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Features.v1.Roles;

public sealed class RoleService(
    RoleManager<GhaylRole> roleManager,
    IdentityDbContext context,
    IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
    ICurrentUser currentUser,
    IUserPermissionService userPermissionService) : IRoleService
{
    private static readonly Expression<Func<GhaylRole, RoleDto>> Projection = role => new RoleDto
    {
        Id = role.Id,
        Name = role.Name ?? string.Empty,
        Description = role.Description
    };

    private RoleManager<GhaylRole> Manager => roleManager ??
        throw new NotFoundException("The role manager could not be resolved.")
            .Localized<IdentityResources>("Identity.RoleManagerNotResolved");

    public async Task<PagedResponse<RoleDto>> GetRolesAsync(
        int pageNumber = 1,
        int pageSize = 20,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        var matches = ApplySearch(ReadRoles(), search);
        var total = await matches.LongCountAsync(cancellationToken).ConfigureAwait(false);

        var number = Math.Max(1, pageNumber);
        var size = Math.Clamp(pageSize, 1, 200);
        var offset = (number - 1L) * size;
        RoleDto[] items = offset >= total
            ? []
            : await ProjectPage(matches, offset, size).ToArrayAsync(cancellationToken).ConfigureAwait(false);

        return new PagedResponse<RoleDto>
        {
            Items = items,
            PageNumber = number,
            PageSize = size,
            TotalCount = total,
            TotalPages = total == 0 ? 0 : (int)Math.Min(int.MaxValue, (total - 1) / size + 1)
        };

        static IQueryable<GhaylRole> ApplySearch(IQueryable<GhaylRole> roles, string? text)
        {
            if (text?.Trim() is not { Length: > 0 } term)
            {
                return roles;
            }

            var fragment = term.ToUpperInvariant();
            return roles.Where(role =>
                (role.Name != null && role.Name.ToUpper().Contains(fragment)) ||
                (role.Description != null && role.Description.ToUpper().Contains(fragment)));
        }

        static IQueryable<RoleDto> ProjectPage(IQueryable<GhaylRole> roles, long start, int limit)
        {
            IQueryable<GhaylRole> ordered = roles.OrderBy(role => role.Name).ThenBy(role => role.Id);

            // Each Skip accepts an Int32. Compose all chunks before executing the page query.
            while (start > 0)
            {
                var chunk = (int)Math.Min(start, int.MaxValue);
                ordered = ordered.Skip(chunk);
                start -= chunk;
            }

            return ordered.Take(limit).Select(Projection);
        }
    }

    public async Task<RoleDto?> GetRoleAsync(string id, CancellationToken cancellationToken = default) =>
        await ReadRoles().Where(role => role.Id == id).Select(Projection)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? throw RoleOperation.MissingRole();

    public async Task<RoleDto> GetWithPermissionsAsync(string id, CancellationToken cancellationToken = default)
    {
        var dto = await GetRoleAsync(id, cancellationToken).ConfigureAwait(false) ?? throw RoleOperation.MissingRole();
        dto.Permissions = await context.RoleClaims.AsNoTracking()
            .Where(c => c.RoleId == dto.Id && c.ClaimType == ClaimConstants.Permission && c.ClaimValue != null)
            .Select(c => c.ClaimValue!)
            .Distinct()
            .OrderBy(value => value)
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return dto;
    }

    public async Task<RoleDto> CreateOrUpdateRoleAsync(
        string roleId,
        string name,
        string description,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RoleOperation.RequireTenant(multiTenantContextAccessor, currentUser);
        var role = string.IsNullOrWhiteSpace(roleId) ? null : await Manager.FindByIdAsync(roleId).ConfigureAwait(false);
        if (role is null)
        {
            if (IsBuiltIn(name))
            {
                throw RoleOperation.Invalid("This role name is reserved.")
                    .Localized<IdentityResources>("Identity.CannotCreateWithSystemRoleName");
            }

            role = new GhaylRole(name, description);
            await SaveRoleAsync(role, Manager.CreateAsync).ConfigureAwait(false);
        }
        else
        {
            if (IsProtected(role))
            {
                throw RoleOperation.Invalid("A system role cannot be modified.")
                    .Localized<IdentityResources>("Identity.SystemRoleCannotBeModified");
            }

            if (IsBuiltIn(name))
            {
                throw RoleOperation.Invalid("A system role name is reserved.")
                    .Localized<IdentityResources>("Identity.CannotRenameToSystemRole");
            }

            var users = await GetAssigneesAsync(role.Id, cancellationToken).ConfigureAwait(false);
            role.Name = name;
            role.Description = description;
            await SaveRoleAsync(role, Manager.UpdateAsync).ConfigureAwait(false);
            await RoleAssignees.InvalidateAsync(users, userPermissionService).ConfigureAwait(false);
        }

        return new RoleDto { Id = role.Id, Name = role.Name ?? string.Empty, Description = role.Description };
    }

    public async Task DeleteRoleAsync(string id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RoleOperation.RequireTenant(multiTenantContextAccessor, currentUser);
        var role = await Manager.FindByIdAsync(id).ConfigureAwait(false) ?? throw RoleOperation.MissingRole();
        if (IsProtected(role))
        {
            throw RoleOperation.Invalid("A system role cannot be deleted.")
                .Localized<IdentityResources>("Identity.SystemRolesCannotBeDeleted");
        }

        // Cascades remove the only links to group-only assignees.
        var users = await GetAssigneesAsync(role.Id, cancellationToken).ConfigureAwait(false);
        await SaveRoleAsync(role, Manager.DeleteAsync).ConfigureAwait(false);
        await RoleAssignees.InvalidateAsync(users, userPermissionService).ConfigureAwait(false);
    }

    public async Task<string> UpdatePermissionsAsync(
        string roleId,
        List<string> permissions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = RoleOperation.RequireTenant(multiTenantContextAccessor, currentUser);
        var role = await Manager.FindByIdAsync(roleId).ConfigureAwait(false) ?? throw RoleOperation.MissingRole();
        if (IsProtected(role))
        {
            throw RoleOperation.Invalid("System role permissions are managed automatically.")
                .Localized<IdentityResources>("Identity.SystemRolePermissionsManaged");
        }

        var stored = await context.RoleClaims
            .Where(c => c.RoleId == role.Id && c.ClaimType == ClaimConstants.Permission)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var requested = AllowedPermissions(permissions, tenant);
        var changes = RolePermissionChanges.Compare(role.Id, stored, requested, removeObsolete: true);
        var users = await GetAssigneesAsync(role.Id, cancellationToken).ConfigureAwait(false);
        await changes.SaveAsync(context, role.Id, currentUser.GetUserId().ToString(), DateTimeOffset.UtcNow,
            cancellationToken).ConfigureAwait(false);
        await RoleAssignees.InvalidateAsync(users, userPermissionService).ConfigureAwait(false);
        return "permissions updated";
    }

    private async Task SaveRoleAsync(GhaylRole role, Func<GhaylRole, Task<IdentityResult>> operation)
    {
        try
        {
            RoleOperation.EnsureSucceeded(await operation(role).ConfigureAwait(false));
        }
        catch
        {
            // Identity validation can fail after the tracked role has already been modified.
            // A later SaveChanges must not persist a rejected edit or a failed delete cascade.
            foreach (var entry in context.ChangeTracker.Entries().ToArray())
            {
                if (ReferenceEquals(entry.Entity, role) ||
                    (entry.State == EntityState.Deleted && IsRoleDependent(entry.Entity, role.Id)))
                {
                    entry.State = EntityState.Detached;
                }
            }

            throw;
        }
    }

    private static bool IsRoleDependent(object entity, string roleId) => entity switch
    {
        IdentityUserRole<string> assignment => assignment.RoleId == roleId,
        GroupRole link => link.RoleId == roleId,
        GhaylRoleClaim claim => claim.RoleId == roleId,
        _ => false
    };

    private IQueryable<GhaylRole> ReadRoles()
    {
        IQueryable<GhaylRole>? roles;
        try
        {
            roles = Manager.Roles;
        }
        catch (NotSupportedException)
        {
            roles = null;
        }

        if (roles is null)
        {
            throw new NotFoundException("The role store is not configured.")
                .Localized<IdentityResources>("Identity.RoleStoreNotConfigured");
        }

        RoleOperation.RequireTenant(multiTenantContextAccessor, currentUser);
        return roles.AsNoTracking();
    }

    private bool IsProtected(GhaylRole role) => IsBuiltIn(role.Name) || IsBuiltIn(role.NormalizedName);

    private bool IsBuiltIn(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var key = Manager.NormalizeKey(name);
        return RoleConstants.DefaultRoles.Any(reserved =>
            string.Equals(name, reserved, StringComparison.OrdinalIgnoreCase) ||
            (key is not null && string.Equals(key, Manager.NormalizeKey(reserved), StringComparison.Ordinal)));
    }

    private static IEnumerable<string> AllowedPermissions(List<string> requested, string tenant)
    {
        if (string.Equals(tenant, MultitenancyConstants.Root.Id, StringComparison.Ordinal))
        {
            return requested;
        }

        var restricted = PermissionConstants.Root.Select(static permission => permission.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return requested.Where(value => !string.IsNullOrWhiteSpace(value) && !restricted.Contains(value.Trim()));
    }

    private Task<string[]> GetAssigneesAsync(string roleId, CancellationToken cancellationToken) =>
        RoleAssignees.Query(roleId, context.UserRoles, context.GroupRoles, context.UserGroups)
            .ToArrayAsync(cancellationToken);
}

internal static class RoleAssignees
{
    internal static IQueryable<string> Query(
        string roleId,
        IQueryable<IdentityUserRole<string>> userRoles,
        IQueryable<GroupRole> groupRoles,
        IQueryable<UserGroup> userGroups)
    {
        var direct = userRoles.Where(link => link.RoleId == roleId).Select(link => link.UserId);
        var inherited = from link in groupRoles
                        join member in userGroups on link.GroupId equals member.GroupId
                        where link.RoleId == roleId
                        select member.UserId;
        return direct.Union(inherited);
    }

    internal static async Task InvalidateAsync(string[] users, IUserPermissionService userPermissionService)
    {
        List<Exception>? failures = null;
        foreach (var userId in users)
        {
            try
            {
                // The write has committed. A disconnected client must not interrupt revocation.
                await userPermissionService.InvalidatePermissionCacheAsync(userId, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception error)
            {
                (failures ??= []).Add(error);
            }
        }

        if (failures is not null)
        {
            throw new AggregateException(failures);
        }
    }
}
