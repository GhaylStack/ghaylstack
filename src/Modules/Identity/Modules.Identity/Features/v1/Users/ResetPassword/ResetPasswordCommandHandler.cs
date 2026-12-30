using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ResetPassword;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.ResetPassword;

public sealed class ResetPasswordCommandHandler(IUserService userService)
    : ICommandHandler<ResetPasswordCommand, string>
{
    public async ValueTask<string> Handle(ResetPasswordCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        await userService.ResetPasswordAsync(
            command.Email, command.Password, command.Token, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return "Password has been reset.";
    }
}
