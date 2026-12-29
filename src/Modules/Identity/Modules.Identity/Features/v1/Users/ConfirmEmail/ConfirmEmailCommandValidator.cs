using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ConfirmEmail;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Users.ConfirmEmail;

public sealed class ConfirmEmailCommandValidator : AbstractValidator<ConfirmEmailCommand>
{
    public ConfirmEmailCommandValidator(IStringLocalizer<SharedResources> localizer)
    {
        RuleFor(confirmation => confirmation.UserId).RequireUserId(localizer);
        RuleFor(confirmation => confirmation.Code)
            .NotEmpty().WithMessage(_ => localizer["Validation.ConfirmationCodeRequired"]);
        RuleFor(confirmation => confirmation.Tenant)
            .NotEmpty().WithMessage(_ => localizer["Validation.TenantRequired"]);
    }
}
