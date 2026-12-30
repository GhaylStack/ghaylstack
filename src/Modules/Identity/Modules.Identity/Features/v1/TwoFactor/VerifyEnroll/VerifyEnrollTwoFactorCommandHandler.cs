using System.Net;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Contracts.v1.TwoFactor;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Features.v1.TwoFactor.Enroll;
using GhaylStack.Modules.Identity.Localization;
using Mediator;
using Microsoft.AspNetCore.Identity;

namespace GhaylStack.Modules.Identity.Features.v1.TwoFactor.VerifyEnroll;

public sealed class VerifyEnrollTwoFactorCommandHandler(
    UserManager<GhaylUser> userManager,
    ICurrentUser currentUser) : ICommandHandler<VerifyEnrollTwoFactorCommand, bool>
{
    public async ValueTask<bool> Handle(
        VerifyEnrollTwoFactorCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var user = await TwoFactorAccount.LoadAsync(userManager, currentUser, cancellationToken).ConfigureAwait(false);
        var provider = userManager.Options.Tokens.AuthenticatorTokenProvider;
        var code = command.Code?.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (string.IsNullOrWhiteSpace(code)
            || !await userManager.VerifyTwoFactorTokenAsync(user, provider, code).ConfigureAwait(false))
        {
            throw new CustomException("Identity.AuthenticatorCodeInvalid", errors: null, statusCode: HttpStatusCode.BadRequest)
                .Localized<IdentityResources>("Identity.AuthenticatorCodeInvalid");
        }

        cancellationToken.ThrowIfCancellationRequested();
        TwoFactorAccount.RequireSuccess(await userManager.SetTwoFactorEnabledAsync(user, true).ConfigureAwait(false));

        cancellationToken.ThrowIfCancellationRequested();
        return true;
    }
}
