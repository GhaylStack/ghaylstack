#nullable enable

using FluentValidation;
using GhaylStack.Framework.Web.Validation;
using GhaylStack.Modules.Files.Contracts.v1.Commands;

namespace GhaylStack.Modules.Files.Features.v1.DeleteFile;

public sealed class DeleteFileCommandValidator : AbstractValidator<DeleteFileCommand>
{
    public DeleteFileCommandValidator() =>
        CommandFields.RequireId(this, static command => command.FileAssetId);
}
