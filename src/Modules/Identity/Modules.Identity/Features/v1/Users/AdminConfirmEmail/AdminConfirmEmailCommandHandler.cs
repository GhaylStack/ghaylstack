using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.AdminConfirmEmail;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.AdminConfirmEmail;

public sealed class AdminConfirmEmailCommandHandler(IUserService userService)
    : ICommandHandler<AdminConfirmEmailCommand, Unit>
{
    public async ValueTask<Unit> Handle(AdminConfirmEmailCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        await userService.AdminConfirmEmailAsync(command.UserId, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
