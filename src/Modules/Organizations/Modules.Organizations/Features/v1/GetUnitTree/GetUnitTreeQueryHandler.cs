using GhaylStack.Modules.Organizations.Authorization;
using GhaylStack.Modules.Organizations.Contracts.v1;
using Mediator;
using Microsoft.EntityFrameworkCore;
using P = GhaylStack.Modules.Organizations.Contracts.Authorization.OrganizationsPermissions;

namespace GhaylStack.Modules.Organizations.Features.v1.GetUnitTree;

public sealed class GetUnitTreeQueryHandler(OrganizationAccess access)
    : IQueryHandler<GetUnitTreeQuery, List<UnitDto>>
{
    public async ValueTask<List<UnitDto>> Handle(GetUnitTreeQuery query, CancellationToken cancellationToken)
    {
        var units = await access.VisibleAsync(P.View, cancellationToken).ConfigureAwait(false);
        return await UnitProjection.Select(units.OrderBy(u => u.SortOrder).ThenBy(u => u.Name).ThenBy(u => u.Id), units)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }
}
