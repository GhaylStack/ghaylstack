using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.GetGroupById;
using GhaylStack.Modules.Identity.Data;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Groups.GetGroupById;

public sealed class GetGroupByIdQueryHandler(IdentityDbContext dbContext)
    : IQueryHandler<GetGroupByIdQuery, GroupDto>
{
    public async ValueTask<GroupDto> Handle(GetGroupByIdQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();
        var groups = GroupViews.Visible(dbContext).Where(group => group.Id == query.Id);
        var result = await GroupViews.ReadAsync(dbContext, groups, false, cancellationToken).ConfigureAwait(false);
        return result.SingleOrDefault() ?? throw GroupViews.Missing(query.Id);
    }
}
