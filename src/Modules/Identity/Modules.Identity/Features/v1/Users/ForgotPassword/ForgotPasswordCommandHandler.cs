using GhaylStack.Framework.Web.Frontend;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ForgotPassword;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.ForgotPassword;

public sealed class ForgotPasswordCommandHandler(IUserService userService, IFrontendOriginResolver originResolver)
    : ICommandHandler<ForgotPasswordCommand, string>
{
    public async ValueTask<string> Handle(ForgotPasswordCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        var origin = originResolver.ResolveForCurrentRequest();
        await userService.ForgotPasswordAsync(command.Email, origin, cancellationToken).ConfigureAwait(false);
        return "Password reset email sent.";
    }
}
