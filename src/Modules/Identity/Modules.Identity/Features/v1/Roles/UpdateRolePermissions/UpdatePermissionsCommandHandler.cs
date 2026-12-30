using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.UpdatePermissions;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Roles.UpdateRolePermissions;

public sealed class UpdatePermissionsCommandHandler(IRoleService roleService)
    : ICommandHandler<UpdatePermissionsCommand, string>
{
    public ValueTask<string> Handle(UpdatePermissionsCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Permissions);
        cancellationToken.ThrowIfCancellationRequested();

        return new(roleService.UpdatePermissionsAsync(command.RoleId, command.Permissions, cancellationToken));
    }
}
