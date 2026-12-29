using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.GetGroups;
using GhaylStack.Modules.Identity.Data;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Groups.GetGroups;

public sealed class GetGroupsQueryHandler(IdentityDbContext dbContext)
    : IQueryHandler<GetGroupsQuery, IEnumerable<GroupDto>>
{
    public async ValueTask<IEnumerable<GroupDto>> Handle(GetGroupsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();
        var groups = GroupViews.Visible(dbContext);
        if (!string.IsNullOrWhiteSpace(query.SearchTerm))
        {
            var term = query.SearchTerm.ToLowerInvariant();
            groups = groups.Where(group => group.Name.ToLower().Contains(term) ||
                (group.Description != null && group.Description.ToLower().Contains(term)));
        }

        return await GroupViews.ReadAsync(dbContext, groups, true, cancellationToken).ConfigureAwait(false);
    }
}
