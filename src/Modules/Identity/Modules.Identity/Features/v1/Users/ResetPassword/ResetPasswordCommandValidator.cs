using FluentValidation;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ResetPassword;

namespace GhaylStack.Modules.Identity.Features.v1.Users.ResetPassword;

public sealed class ResetPasswordCommandValidator : AbstractValidator<ResetPasswordCommand>
{
    private const int MinimumPasswordLength = 6;

    public ResetPasswordCommandValidator()
    {
        RuleFor(reset => reset.Email).NotEmpty().EmailAddress();
        RuleFor(reset => reset.Password).NotEmpty().MinimumLength(MinimumPasswordLength);
        RuleFor(reset => reset.Token).NotEmpty();
    }
}
