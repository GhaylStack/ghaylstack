#nullable enable

using FluentValidation;
using GhaylStack.Framework.Web.Validation;
using GhaylStack.Modules.Files.Contracts.v1.Commands;

namespace GhaylStack.Modules.Files.Features.v1.RestoreFile;

public sealed class RestoreFileCommandValidator : AbstractValidator<RestoreFileCommand>
{
    public RestoreFileCommandValidator() =>
        CommandFields.RequireId(this, static command => command.FileAssetId);
}
