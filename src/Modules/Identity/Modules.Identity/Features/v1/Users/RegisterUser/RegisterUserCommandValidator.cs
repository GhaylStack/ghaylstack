using System.Linq.Expressions;
using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Users.RegisterUser;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Users.RegisterUser;

public sealed class RegisterUserCommandValidator : AbstractValidator<RegisterUserCommand>
{
    public RegisterUserCommandValidator(IStringLocalizer<SharedResources> localizer)
    {
        CheckName(user => user.FirstName, "Validation.FirstNameRequired", "Validation.FirstNameMaxLength");
        CheckName(user => user.LastName, "Validation.LastNameRequired", "Validation.LastNameMaxLength");

        RuleFor(user => user.Email)
            .NotEmpty().WithMessage(_ => localizer["Validation.EmailRequired"])
            .EmailAddress().WithMessage(_ => localizer["Validation.EmailInvalid"]);
        RuleFor(user => user.UserName)
            .NotEmpty().WithMessage(_ => localizer["Validation.UsernameRequired"])
            .MinimumLength(3).WithMessage(_ => localizer["Validation.UsernameMinLength"])
            .MaximumLength(50).WithMessage(_ => localizer["Validation.UsernameMaxLength"]);

        RuleFor(user => user.Password)
            .NotEmpty().WithMessage(_ => localizer["Validation.PasswordRequired"])
            .MinimumLength(6).WithMessage(_ => localizer["Validation.PasswordMinLength"]);
        RuleFor(user => user.ConfirmPassword)
            .NotEmpty().WithMessage(_ => localizer["Validation.PasswordConfirmationRequired"])
            .Equal(user => user.Password).WithMessage(_ => localizer["Validation.PasswordsDoNotMatch"]);

        RuleFor(user => user.PhoneNumber)
            .MaximumLength(20).WithMessage(_ => localizer["Validation.PhoneNumberMaxLength"]);

        void CheckName(Expression<Func<RegisterUserCommand, string>> name, string requiredKey, string limitKey)
        {
            RuleFor(name)
                .NotEmpty().WithMessage(_ => localizer[requiredKey])
                .MaximumLength(100).WithMessage(_ => localizer[limitKey]);
        }
    }
}
