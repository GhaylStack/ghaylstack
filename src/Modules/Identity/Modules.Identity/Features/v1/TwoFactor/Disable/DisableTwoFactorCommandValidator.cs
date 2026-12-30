#nullable enable

using FluentValidation;
using GhaylStack.Framework.Web.Validation;
using GhaylStack.Modules.Identity.Contracts.v1.TwoFactor;

namespace GhaylStack.Modules.Identity.Features.v1.TwoFactor.Disable;

public sealed class DisableTwoFactorCommandValidator : AbstractValidator<DisableTwoFactorCommand>
{
    public DisableTwoFactorCommandValidator() =>
        CommandFields.RequireText(this, static command => command.CurrentPassword);
}
