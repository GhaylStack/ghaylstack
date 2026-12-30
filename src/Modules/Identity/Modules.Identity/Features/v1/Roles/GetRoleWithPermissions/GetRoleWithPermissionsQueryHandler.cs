using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.GetRoleWithPermissions;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Roles.GetRoleWithPermissions;

public sealed class GetRoleWithPermissionsQueryHandler(IRoleService roleService)
    : IQueryHandler<GetRoleWithPermissionsQuery, RoleDto>
{
    public ValueTask<RoleDto> Handle(GetRoleWithPermissionsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        return new(roleService.GetWithPermissionsAsync(query.Id, cancellationToken));
    }
}
