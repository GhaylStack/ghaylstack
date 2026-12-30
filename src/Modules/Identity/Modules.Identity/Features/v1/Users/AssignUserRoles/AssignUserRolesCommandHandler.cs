using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.AssignUserRoles;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.AssignUserRoles;

public sealed class AssignUserRolesCommandHandler(IUserService userService)
    : ICommandHandler<AssignUserRolesCommand, string>
{
    public ValueTask<string> Handle(AssignUserRolesCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.UserRoles);
        cancellationToken.ThrowIfCancellationRequested();

        return new(userService.AssignRolesAsync(command.UserId, command.UserRoles, cancellationToken));
    }
}
