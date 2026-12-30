using FluentValidation;
using GhaylStack.Modules.Identity.Contracts.v1.TwoFactor;

namespace GhaylStack.Modules.Identity.Features.v1.TwoFactor.Disable;

public sealed class DisableTwoFactorCommandValidator : AbstractValidator<DisableTwoFactorCommand>
{
    public DisableTwoFactorCommandValidator()
    {
        RuleFor(static command => command.CurrentPassword).NotEmpty();
    }
}
