using System.Net;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.TwoFactor;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Mediator;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Identity.Features.v1.TwoFactor.Enroll;

public sealed class EnrollTwoFactorCommandHandler(
    UserManager<GhaylUser> userManager,
    ICurrentUser currentUser,
    IOptions<TwoFactorOptions> options)
    : ICommandHandler<EnrollTwoFactorCommand, TwoFactorEnrollmentResponse>
{
    public async ValueTask<TwoFactorEnrollmentResponse> Handle(
        EnrollTwoFactorCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var user = await TwoFactorAccount.LoadAsync(userManager, currentUser, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(options.Value.Issuer))
        {
            throw TwoFactorAccount.KeyFailure();
        }

        var issuer = Uri.EscapeDataString(options.Value.Issuer);
        var label = string.IsNullOrWhiteSpace(user.Email) ? user.UserName : user.Email;
        if (string.IsNullOrWhiteSpace(label))
        {
            label = user.Id;
        }

        var reset = await userManager.ResetAuthenticatorKeyAsync(user).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!reset.Succeeded)
        {
            throw TwoFactorAccount.KeyFailure();
        }

        var key = await userManager.GetAuthenticatorKeyAsync(user).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(key))
        {
            throw TwoFactorAccount.KeyFailure();
        }

        // Authenticator labels may retain the account separator, while reserved query delimiters remain encoded.
        var accountLabel = Uri.EscapeDataString(label).Replace("%40", "@", StringComparison.Ordinal);
        var uri = $"otpauth://totp/{issuer}:{accountLabel}"
            + $"?secret={Uri.EscapeDataString(key)}&issuer={issuer}&digits=6";
        return new TwoFactorEnrollmentResponse(key, uri);
    }
}

internal static class TwoFactorAccount
{
    internal static async Task<GhaylUser> LoadAsync(
        UserManager<GhaylUser> manager,
        ICurrentUser actor,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var id = actor.IsAuthenticated() ? actor.GetUserId() : Guid.Empty;
        var tenant = id == Guid.Empty ? null : actor.GetTenant();
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(tenant) || actor.GetUserClaims() is not { } claims
            || claims.Any(c => c.Type is ClaimConstants.ActorSubject or ClaimConstants.ActorTenant
                || (c.Type == ClaimConstants.Tenant && c.Value != tenant)))
        {
            throw new UnauthorizedException("Identity.InvalidCredentials").Localized<IdentityResources>("Identity.InvalidCredentials");
        }

        var owner = id.ToString("D");
        var user = await manager.FindByIdAsync(owner).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (user is null || !user.IsActive || !Guid.TryParse(user.Id, out var account) || account != id)
        {
            throw new NotFoundException("Identity.UserNotFoundById").Localized<IdentityResources>("Identity.UserNotFoundById", owner);
        }

        return user;
    }

    internal static CustomException KeyFailure() =>
        new CustomException("Identity.FailedToGenerateAuthenticatorKey", errors: null, statusCode: HttpStatusCode.InternalServerError)
            .Localized<IdentityResources>("Identity.FailedToGenerateAuthenticatorKey");

    internal static void RequireSuccess(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new CustomException("Error.BadRequest", errors: null, statusCode: HttpStatusCode.BadRequest)
                .Localized<SharedResources>("Error.BadRequest");
        }
    }
}
