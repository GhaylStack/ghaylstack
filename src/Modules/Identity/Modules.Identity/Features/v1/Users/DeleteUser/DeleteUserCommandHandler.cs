using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.DeleteUser;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.DeleteUser;

public sealed class DeleteUserCommandHandler(IUserService userService)
    : ICommandHandler<DeleteUserCommand, Unit>
{
    public async ValueTask<Unit> Handle(DeleteUserCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        await userService.DeleteAsync(command.Id, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
