using FluentValidation;
using GhaylStack.Modules.Identity.Contracts.v1.TwoFactor;

namespace GhaylStack.Modules.Identity.Features.v1.TwoFactor.VerifyEnroll;

public sealed class VerifyEnrollTwoFactorCommandValidator : AbstractValidator<VerifyEnrollTwoFactorCommand>
{
    public VerifyEnrollTwoFactorCommandValidator()
    {
        RuleFor(static command => command.Code)
            .NotEmpty()
            .Length(6, 10);
    }
}
