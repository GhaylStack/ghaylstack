using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.GetRole;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Roles.GetRoleById;

public sealed class GetRoleByIdQueryHandler(IRoleService roleService)
    : IQueryHandler<GetRoleQuery, RoleDto?>
{
    public ValueTask<RoleDto?> Handle(GetRoleQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        return new(roleService.GetRoleAsync(query.Id, cancellationToken));
    }
}
