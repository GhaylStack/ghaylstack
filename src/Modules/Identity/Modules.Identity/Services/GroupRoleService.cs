using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Services;

public sealed class GroupRoleService(IdentityDbContext dbContext) : IGroupRoleService
{
    public async Task<IReadOnlyList<string>> GetUserGroupRolesAsync(
        string userId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(userId);
        var roleIds = GroupRoleIds(dbContext, userId);
        return await dbContext.Roles
            .Where(role => role.Name != null && roleIds.Contains(role.Id))
            .Select(role => role.Name!)
            .Distinct()
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    // Keep all four filtered sets in the query. A dangling membership or a
    // group owned by a different tenant must not yield even a valid role ID.
    internal static IQueryable<string> GroupRoleIds(IdentityDbContext db, string userId) =>
        from user in db.Users
        join member in db.UserGroups on user.Id equals member.UserId
        join team in db.Groups on member.GroupId equals team.Id
        join assignment in db.GroupRoles on team.Id equals assignment.GroupId
        where user.Id == userId
        select assignment.RoleId;
}
