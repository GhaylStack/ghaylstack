using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.DeleteRole;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Roles.DeleteRole;

public sealed class DeleteRoleCommandHandler(IRoleService roleService)
    : ICommandHandler<DeleteRoleCommand, Unit>
{
    public async ValueTask<Unit> Handle(DeleteRoleCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        await roleService.DeleteRoleAsync(command.Id, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
