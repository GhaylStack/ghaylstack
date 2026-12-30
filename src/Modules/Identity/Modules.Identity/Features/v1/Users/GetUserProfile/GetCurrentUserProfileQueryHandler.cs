using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.GetUserProfile;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.GetUserProfile;

public sealed class GetCurrentUserProfileQueryHandler(IUserService userService)
    : IQueryHandler<GetCurrentUserProfileQuery, UserDto>
{
    public ValueTask<UserDto> Handle(GetCurrentUserProfileQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        return new(userService.GetAsync(query.UserId, cancellationToken));
    }
}
