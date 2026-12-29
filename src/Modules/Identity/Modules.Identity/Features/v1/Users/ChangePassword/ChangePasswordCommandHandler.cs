using GhaylStack.Framework.Core.Context;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ChangePassword;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.ChangePassword;

public sealed class ChangePasswordCommandHandler(IUserService userService, ICurrentUser currentUser)
    : ICommandHandler<ChangePasswordCommand, string>
{
    public async ValueTask<string> Handle(ChangePasswordCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        var subject = AuthenticatedAccount.RequireId(
            currentUser, static () => new InvalidOperationException("User is not authenticated."));
        await userService.ChangePasswordAsync(
            command.Password, command.NewPassword, command.ConfirmNewPassword, subject, cancellationToken)
            .ConfigureAwait(false);

        // Existing clients depend on this historical response text.
        return "password reset email sent";
    }
}
