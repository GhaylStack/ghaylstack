using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.AdminRevokeSession;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.AdminRevokeSession;

public sealed class AdminRevokeSessionCommandValidator : AbstractValidator<AdminRevokeSessionCommand>
{
    public AdminRevokeSessionCommandValidator(IStringLocalizer<SharedResources> localizer)
    {
        RuleFor(revocation => revocation.UserId).RequireUserId(localizer);
        RuleFor(revocation => revocation.SessionId)
            .NotEmpty().WithMessage(_ => localizer["Validation.SessionIdRequired"]);
        RuleFor(revocation => revocation.Reason).LimitRevocationReason(localizer);
    }
}
