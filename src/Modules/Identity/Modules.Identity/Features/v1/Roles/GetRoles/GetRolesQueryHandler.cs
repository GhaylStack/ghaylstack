using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.GetRoles;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Roles.GetRoles;

public sealed class GetRolesQueryHandler(IRoleService roleService)
    : IQueryHandler<GetRolesQuery, PagedResponse<RoleDto>>
{
    public ValueTask<PagedResponse<RoleDto>> Handle(GetRolesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        return new(roleService.GetRolesAsync(
            query.PageNumber ?? 1,
            query.PageSize ?? 20,
            query.Search,
            cancellationToken));
    }
}
