using FluentValidation;
using GhaylStack.Modules.Files.Contracts.v1.Commands;

namespace GhaylStack.Modules.Files.Features.v1.DeleteFile;

public sealed class DeleteFileCommandValidator : AbstractValidator<DeleteFileCommand>
{
    public DeleteFileCommandValidator()
    {
        RuleFor(static command => command.FileAssetId).NotEmpty();
    }
}
