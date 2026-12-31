using FluentValidation;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ResetPassword;

namespace GhaylStack.Modules.Identity.Features.v1.Users.ResetPassword;

public sealed class ResetPasswordCommandValidator : AbstractValidator<ResetPasswordCommand>
{
    public ResetPasswordCommandValidator()
    {
        RequiredEmailPolicy.Apply(RuleFor(command => command.Email));
        RuleFor(command => command.Password).NotEmpty().MinimumLength(6);
        RuleFor(command => command.Token).NotEmpty();
    }
}
