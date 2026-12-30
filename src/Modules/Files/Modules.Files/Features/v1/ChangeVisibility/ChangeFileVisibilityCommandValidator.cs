using FluentValidation;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Files.Features.v1.ChangeVisibility;

public sealed class ChangeFileVisibilityCommandValidator : AbstractValidator<ChangeFileVisibilityCommand>
{
    public ChangeFileVisibilityCommandValidator(IStringLocalizer<FilesResources> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(static command => command.FileAssetId).NotEmpty();
        RuleFor(static command => command.Visibility)
            .IsInEnum()
            .WithMessage(_ => localizer["Files.VisibilityInvalid"].Value);
    }
}
