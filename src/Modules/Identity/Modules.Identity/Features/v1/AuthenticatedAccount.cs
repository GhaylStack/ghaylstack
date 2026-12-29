using System.Net;
using System.Security.Claims;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;

namespace GhaylStack.Modules.Identity.Features.v1;

internal static class AuthenticatedAccount
{
    internal static string RequireId(ICurrentUser current, Func<Exception>? anonymousError = null)
    {
        if (!current.IsAuthenticated())
        {
            throw anonymousError?.Invoke() ?? new UnauthorizedException();
        }

        Guid account;
        try
        {
            account = current.GetUserId();
        }
        catch (FormatException)
        {
            throw new UnauthorizedException();
        }

        if (account == Guid.Empty)
        {
            throw new UnauthorizedException("No current user.").Localized("Error.NoCurrentUser");
        }

        var home = current.GetTenant();
        if (string.IsNullOrWhiteSpace(home))
        {
            throw new UnauthorizedException("Missing tenant context.").Localized("Error.InvalidTenant");
        }

        foreach (var claim in current.GetUserClaims() ?? [])
        {
            if (claim.Type == ClaimConstants.Tenant && claim.Value != home)
            {
                throw new UnauthorizedException();
            }

            if (claim.Type is ClaimTypes.NameIdentifier or "sub" &&
                (!Guid.TryParse(claim.Value, out var subject) || subject != account))
            {
                throw new UnauthorizedException();
            }
        }

        return account.ToString("D");
    }

    internal static (string Actor, string Reason) BindRevocation(
        ICurrentUser current, Guid userId, string? reason, Guid? sessionId = null)
    {
        var actor = RequireId(current);
        if (userId == Guid.Empty)
        {
            throw BadRequest().Localized("Validation.UserIdRequired");
        }

        if (sessionId == Guid.Empty)
        {
            throw BadRequest().Localized("Validation.SessionIdRequired");
        }

        if (reason is { Length: > 500 })
        {
            throw BadRequest().Localized("Validation.ReasonMaxLength");
        }

        return (actor, reason ?? "Revoked by administrator");

        static CustomException BadRequest() => new(
            "Error.BadRequest", errors: null, statusCode: HttpStatusCode.BadRequest);
    }
}
