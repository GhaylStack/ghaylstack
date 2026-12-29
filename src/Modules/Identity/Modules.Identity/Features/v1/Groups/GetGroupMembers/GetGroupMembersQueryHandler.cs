using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.GetGroupMembers;
using GhaylStack.Modules.Identity.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Features.v1.Groups.GetGroupMembers;

public sealed class GetGroupMembersQueryHandler(IdentityDbContext dbContext)
    : IQueryHandler<GetGroupMembersQuery, IEnumerable<GroupMemberDto>>
{
    public async ValueTask<IEnumerable<GroupMemberDto>> Handle(
        GetGroupMembersQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();
        var selected = GroupViews.Visible(dbContext).Where(item => item.Id == query.GroupId);
        if (!await selected.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            throw GroupViews.Missing(query.GroupId);
        }

        var members =
            from entry in dbContext.UserGroups.AsNoTracking()
            join visible in selected on entry.GroupId equals visible.Id
            join user in dbContext.Users.AsNoTracking() on entry.UserId equals user.Id
            orderby user.UserName, user.Id
            select new GroupMemberDto
            {
                UserId = user.Id,
                UserName = user.UserName,
                Email = user.Email,
                FirstName = user.FirstName,
                LastName = user.LastName,
                AddedAt = entry.AddedAt,
                AddedBy = entry.AddedBy
            };

        return await members.ToListAsync(cancellationToken).ConfigureAwait(false);
    }
}
