using FluentValidation;
using GhaylStack.Modules.Files.Contracts.v1.Commands;

namespace GhaylStack.Modules.Files.Features.v1.RestoreFile;

public sealed class RestoreFileCommandValidator : AbstractValidator<RestoreFileCommand>
{
    public RestoreFileCommandValidator()
    {
        RuleFor(static command => command.FileAssetId).NotEmpty();
    }
}
