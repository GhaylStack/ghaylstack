using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.GetUserPermissions;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.GetUserPermissions;

public sealed class GetCurrentUserPermissionsQueryHandler(IUserService userService)
    : IQueryHandler<GetCurrentUserPermissionsQuery, List<string>?>
{
    public ValueTask<List<string>?> Handle(GetCurrentUserPermissionsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        return new(userService.GetPermissionsAsync(query.UserId, cancellationToken));
    }
}
