using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.UpsertRole;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Roles.UpsertRole;

public sealed class UpsertRoleCommandHandler(IRoleService roleService)
    : ICommandHandler<UpsertRoleCommand, RoleDto>
{
    public ValueTask<RoleDto> Handle(UpsertRoleCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        return new(roleService.CreateOrUpdateRoleAsync(
            command.Id,
            command.Name,
            command.Description ?? string.Empty,
            cancellationToken));
    }
}
