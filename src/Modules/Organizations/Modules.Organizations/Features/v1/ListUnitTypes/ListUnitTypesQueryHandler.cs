using GhaylStack.Modules.Organizations.Authorization;
using GhaylStack.Modules.Organizations.Contracts.v1;
using GhaylStack.Modules.Organizations.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;
using P = GhaylStack.Modules.Organizations.Contracts.Authorization.OrganizationsPermissions;

namespace GhaylStack.Modules.Organizations.Features.v1.ListUnitTypes;

public sealed class ListUnitTypesQueryHandler(OrganizationsDbContext db, OrganizationAccess access)
    : IQueryHandler<ListUnitTypesQuery, List<UnitTypeDto>>
{
    public async ValueTask<List<UnitTypeDto>> Handle(ListUnitTypesQuery query, CancellationToken cancellationToken)
    {
        await access.RequireAsync(P.View, cancellationToken).ConfigureAwait(false);
        return await db.UnitTypes.OrderBy(t => t.Name).Select(t => new UnitTypeDto(t.Id, t.Name, t.ArabicName))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }
}
