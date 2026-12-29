using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Users.GetUserGroups;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Features.v1.Groups;
using GhaylStack.Modules.Identity.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Features.v1.Users.GetUserGroups;

public sealed class GetUserGroupsQueryHandler(IdentityDbContext dbContext)
    : IQueryHandler<GetUserGroupsQuery, IEnumerable<GroupDto>>
{
    public async ValueTask<IEnumerable<GroupDto>> Handle(
        GetUserGroupsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();
        var groups = GroupViews.Visible(dbContext);
        if (!await dbContext.Users.AnyAsync(user => user.Id == query.UserId, cancellationToken).ConfigureAwait(false))
        {
            throw new NotFoundException("User not found.")
                .Localized<IdentityResources>("Identity.UserNotFoundById", query.UserId);
        }

        groups = groups.Where(group => dbContext.UserGroups.Any(
            member => member.GroupId == group.Id && member.UserId == query.UserId));

        return await GroupViews.ReadAsync(dbContext, groups, true, cancellationToken).ConfigureAwait(false);
    }
}
