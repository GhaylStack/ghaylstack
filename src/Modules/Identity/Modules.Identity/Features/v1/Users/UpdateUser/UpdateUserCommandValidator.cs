using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Users.UpdateUser;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Users.UpdateUser;

public sealed class UpdateUserCommandValidator : AbstractValidator<UpdateUserCommand>
{
    private const int NameLimit = 50;

    public UpdateUserCommandValidator(IStringLocalizer<SharedResources> localizer)
    {
        RuleFor(change => change.Id).RequireUserId(localizer);
        RuleFor(change => change.FirstName)
            .MaximumLength(NameLimit)
            .When(change => !string.IsNullOrWhiteSpace(change.FirstName));
        RuleFor(change => change.LastName)
            .MaximumLength(NameLimit)
            .When(change => !string.IsNullOrWhiteSpace(change.LastName));
        RuleFor(change => change.PhoneNumber)
            .MaximumLength(15)
            .When(change => !string.IsNullOrWhiteSpace(change.PhoneNumber));

        RuleFor(change => change.Image!).SetValidator(new UserImageValidator(localizer));
        RuleFor(change => change)
            .Must(change => !change.DeleteCurrentImage || change.Image is null)
            .WithMessage(_ => localizer["Validation.ImageUploadDeleteConflict"]);

        RuleFor(change => change.Locale)
            .Must(IsAcceptedLocale)
            .WithMessage(_ => localizer["Validation.UnsupportedLocale"]);
    }

    // The profile wire contract also accepts the legacy locale value.
    private static bool IsAcceptedLocale(string? value) =>
        string.IsNullOrWhiteSpace(value) || value is "en-US" or "ar-OM" or "pt-BR";
}
