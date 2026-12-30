using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.GetUsers;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.GetUsers;

public sealed class GetUsersQueryHandler(IUserService userService)
    : IQueryHandler<GetUsersQuery, List<UserDto>>
{
    public ValueTask<List<UserDto>> Handle(GetUsersQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        return new(userService.GetListAsync(cancellationToken));
    }
}
