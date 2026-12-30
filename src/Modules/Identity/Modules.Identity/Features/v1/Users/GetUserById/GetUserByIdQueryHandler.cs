using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.GetUser;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.GetUserById;

public sealed class GetUserByIdQueryHandler(IUserService userService)
    : IQueryHandler<GetUserQuery, UserDto>
{
    public ValueTask<UserDto> Handle(GetUserQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        return new(userService.GetAsync(query.Id, cancellationToken));
    }
}
