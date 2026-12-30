using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ConfirmEmail;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.ConfirmEmail;

public sealed class ConfirmEmailCommandHandler(IUserService userService)
    : ICommandHandler<ConfirmEmailCommand, string>
{
    public ValueTask<string> Handle(ConfirmEmailCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        return new(userService.ConfirmEmailAsync(
            command.UserId,
            command.Code,
            command.Tenant,
            cancellationToken));
    }
}
