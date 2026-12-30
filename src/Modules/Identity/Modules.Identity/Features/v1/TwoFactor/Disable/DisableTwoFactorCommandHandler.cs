using System.Net;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Contracts.v1.TwoFactor;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Features.v1.TwoFactor.Enroll;
using GhaylStack.Modules.Identity.Localization;
using Mediator;
using Microsoft.AspNetCore.Identity;

namespace GhaylStack.Modules.Identity.Features.v1.TwoFactor.Disable;

public sealed class DisableTwoFactorCommandHandler(
    UserManager<GhaylUser> userManager,
    ICurrentUser currentUser) : ICommandHandler<DisableTwoFactorCommand, bool>
{
    public async ValueTask<bool> Handle(
        DisableTwoFactorCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var user = await TwoFactorAccount.LoadAsync(userManager, currentUser, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(command.CurrentPassword)
            || !await userManager.CheckPasswordAsync(user, command.CurrentPassword).ConfigureAwait(false))
        {
            throw new CustomException("Identity.CurrentPasswordIncorrect", errors: null, statusCode: HttpStatusCode.Unauthorized)
                .Localized<IdentityResources>("Identity.CurrentPasswordIncorrect");
        }

        cancellationToken.ThrowIfCancellationRequested();
        TwoFactorAccount.RequireSuccess(await userManager.SetTwoFactorEnabledAsync(user, false).ConfigureAwait(false));

        // The provider exposes two separate writes. Finish retiring the key even if the request was cancelled.
        var reset = await userManager.ResetAuthenticatorKeyAsync(user).ConfigureAwait(false);
        if (!reset.Succeeded)
        {
            throw TwoFactorAccount.KeyFailure();
        }

        cancellationToken.ThrowIfCancellationRequested();
        return true;
    }
}
