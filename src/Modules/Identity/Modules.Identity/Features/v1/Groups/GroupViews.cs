using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Features.v1.Groups;

internal static class GroupViews
{
    internal static string Tenant(IdentityDbContext db) =>
        db.TenantInfo?.Id is { } id && !string.IsNullOrWhiteSpace(id)
            ? id
            : throw new UnauthorizedException("Missing tenant context.").Localized("Error.InvalidTenant");

    internal static IQueryable<Group> Visible(IdentityDbContext db)
    {
        _ = Tenant(db);
        return db.Groups.AsNoTracking().Where(group => !group.IsDeleted);
    }

    internal static CustomException Missing(Guid id) =>
        new NotFoundException("Group not found.").Localized<IdentityResources>("Identity.GroupNotFound", id);

    internal static async Task<IReadOnlyList<GroupDto>> ReadAsync(
        IdentityDbContext db, IQueryable<Group> groups, bool useIdForMissingRole, CancellationToken token)
    {
        var rows = await groups.OrderBy(group => group.Name).ThenBy(group => group.Id)
            .Select(group => new
            {
                group.Id,
                group.Name,
                group.Description,
                group.IsDefault,
                group.IsSystemGroup,
                group.CreatedOnUtc,
                Count = db.UserGroups.Count(link => link.GroupId == group.Id)
            })
            .ToListAsync(token).ConfigureAwait(false);

        if (rows.Count == 0)
        {
            return [];
        }

        // A left join preserves the link ID when its role cannot be resolved in this tenant.
        var links = await (
            from link in db.GroupRoles.AsNoTracking()
            join groupRow in groups on link.GroupId equals groupRow.Id
            join role in db.Roles.AsNoTracking() on link.RoleId equals role.Id into roles
            from match in roles.DefaultIfEmpty()
            orderby link.GroupId, link.RoleId
            select new { link.GroupId, link.RoleId, Name = match == null ? null : match.Name })
            .ToListAsync(token).ConfigureAwait(false);
        var byGroup = links.ToLookup(link => link.GroupId);
        var result = new List<GroupDto>(rows.Count);
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            var ids = new List<string>();
            var names = new List<string>();
            foreach (var link in byGroup[row.Id])
            {
                ids.Add(link.RoleId);
                if (link.Name != null || useIdForMissingRole)
                {
                    names.Add(link.Name ?? link.RoleId);
                }
            }

            result.Add(new GroupDto
            {
                Id = row.Id,
                Name = row.Name,
                Description = row.Description,
                IsDefault = row.IsDefault,
                IsSystemGroup = row.IsSystemGroup,
                CreatedAt = row.CreatedOnUtc,
                MemberCount = row.Count,
                RoleIds = ids.AsReadOnly(),
                RoleNames = names.AsReadOnly()
            });
        }

        return result.AsReadOnly();
    }
}
