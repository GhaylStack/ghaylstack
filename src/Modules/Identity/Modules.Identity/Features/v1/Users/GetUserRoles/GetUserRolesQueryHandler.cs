using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.GetUserRoles;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.GetUserRoles;

public sealed class GetUserRolesQueryHandler(IUserService userService)
    : IQueryHandler<GetUserRolesQuery, List<UserRoleDto>>
{
    public ValueTask<List<UserRoleDto>> Handle(GetUserRolesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        return new(userService.GetUserRolesAsync(query.UserId, cancellationToken));
    }
}
