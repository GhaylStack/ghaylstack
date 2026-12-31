using System;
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
        const int MaxNameLength = 100;

        Required(user => user.FirstName, _ => localizer["Validation.FirstNameRequired"].Value)
            .MaximumLength(MaxNameLength)
            .WithMessage(_ => localizer["Validation.FirstNameMaxLength"].Value);

        Required(user => user.LastName, _ => localizer["Validation.LastNameRequired"].Value)
            .MaximumLength(MaxNameLength)
            .WithMessage(_ => localizer["Validation.LastNameMaxLength"].Value);

        Required(user => user.Email, _ => localizer["Validation.EmailRequired"].Value)
            .EmailAddress()
            .WithMessage(_ => localizer["Validation.EmailInvalid"].Value);

        Required(user => user.UserName, _ => localizer["Validation.UsernameRequired"].Value)
            .MinimumLength(3)
            .WithMessage(_ => localizer["Validation.UsernameMinLength"].Value)
            .MaximumLength(50)
            .WithMessage(_ => localizer["Validation.UsernameMaxLength"].Value);

        Required(user => user.Password, _ => localizer["Validation.PasswordRequired"].Value)
            .MinimumLength(6)
            .WithMessage(_ => localizer["Validation.PasswordMinLength"].Value);

        Required(user => user.ConfirmPassword, _ => localizer["Validation.PasswordConfirmationRequired"].Value)
            .Equal(user => user.Password, StringComparer.Ordinal)
            .WithMessage(_ => localizer["Validation.PasswordsDoNotMatch"].Value);

        RuleFor(user => user.PhoneNumber)
            .MaximumLength(20)
            .WithMessage(_ => localizer["Validation.PhoneNumberMaxLength"].Value);

        IRuleBuilderOptions<RegisterUserCommand, string> Required(
            Expression<Func<RegisterUserCommand, string>> field,
            Func<RegisterUserCommand, string> message) =>
            RuleFor(field).NotEmpty().WithMessage(message);
    }
}
