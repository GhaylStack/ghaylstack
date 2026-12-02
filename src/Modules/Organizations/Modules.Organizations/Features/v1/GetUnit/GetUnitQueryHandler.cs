using GhaylStack.Modules.Organizations.Authorization;
using GhaylStack.Modules.Organizations.Contracts.v1;
using Mediator;
using Microsoft.EntityFrameworkCore;
using P = GhaylStack.Modules.Organizations.Contracts.Authorization.OrganizationsPermissions;

namespace GhaylStack.Modules.Organizations.Features.v1.GetUnit;

public sealed class GetUnitQueryHandler(OrganizationAccess access)
    : IQueryHandler<GetUnitQuery, UnitDto>
{
    public async ValueTask<UnitDto> Handle(GetUnitQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var units = await access.VisibleAsync(P.View, cancellationToken).ConfigureAwait(false);
        return await UnitProjection.Select(units.Where(u => u.Id == query.Id), units)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? throw OrganizationErrors.Missing();
    }
}
