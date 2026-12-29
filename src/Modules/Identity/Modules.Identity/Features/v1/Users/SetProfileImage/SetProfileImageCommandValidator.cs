using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Storage;
using GhaylStack.Modules.Identity.Contracts.v1.Users.SetProfileImage;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Users.SetProfileImage;

public sealed class SetProfileImageCommandValidator : AbstractValidator<SetProfileImageCommand>
{
    public SetProfileImageCommandValidator(IStringLocalizer<SharedResources> localizer)
    {
        RuleFor(profile => profile.ImageUrl)
            .Must(value => string.IsNullOrWhiteSpace(value) || ClientImageUrl.IsValid(value))
            .WithMessage(_ => localizer["Validation.ImageUrlInvalid"]);
    }
}
