using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.TwoFactor;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Identity.Features.v1.TwoFactor.Disable
{
    public static class DisableTwoFactorEndpoint
    {
        internal static RouteHandlerBuilder MapDisableTwoFactorEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/2fa/disable",
                static async (DisableTwoFactorCommand command, IMediator mediator, CancellationToken ct) =>
                {
                    var value = await mediator.Send(command, ct).ConfigureAwait(false);
                    return TypedResults.Ok(new { success = value });
                })
                .RequireAuthorization()
                .DescribeOperation(
                    "DisableTwoFactor",
                    "Disable TOTP for the current user",
                    "Turns off 2FA after confirming the current password. Also rotates the authenticator secret so a re-enroll starts fresh.")
                .Reports(200, 400, 401);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.TwoFactor.Enroll
{
    public static class EnrollTwoFactorEndpoint
    {
        internal static RouteHandlerBuilder MapEnrollTwoFactorEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/2fa/enroll",
                static (IMediator mediator, CancellationToken ct) =>
                    HttpReply.Ok(mediator.Send(new EnrollTwoFactorCommand(), ct)))
                .RequireAuthorization()
                .DescribeOperation(
                    "EnrollTwoFactor",
                    "Begin TOTP enrollment",
                    "Generates (or rotates) the current user's authenticator shared secret and returns it plus an otpauth:// URI for QR rendering. 2FA is NOT enabled until the caller confirms with /2fa/verify.")
                .Reports<TwoFactorEnrollmentResponse>(200, 401);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.TwoFactor.VerifyEnroll
{
    public static class VerifyEnrollTwoFactorEndpoint
    {
        internal static RouteHandlerBuilder MapVerifyEnrollTwoFactorEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/2fa/verify",
                static async (VerifyEnrollTwoFactorCommand command, IMediator mediator, CancellationToken ct) =>
                {
                    var value = await mediator.Send(command, ct).ConfigureAwait(false);
                    return TypedResults.Ok(new { success = value });
                })
                .RequireAuthorization()
                .DescribeOperation(
                    "VerifyEnrollTwoFactor",
                    "Confirm TOTP enrollment",
                    "Verifies the 6-digit code from the authenticator app. On success, 2FA is enabled and subsequent logins must include a code.")
                .Reports(200, 400, 401);
    }
}
