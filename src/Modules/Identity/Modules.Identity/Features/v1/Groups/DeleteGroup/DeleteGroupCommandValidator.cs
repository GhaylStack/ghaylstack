using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.DeleteGroup;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Groups.DeleteGroup;

public sealed class DeleteGroupCommandValidator : AbstractValidator<DeleteGroupCommand>
{
    public DeleteGroupCommandValidator(IStringLocalizer<SharedResources> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(static command => command.Id)
            .NotEmpty()
            .WithMessage(_ => localizer["Validation.GroupIdRequired"]);
    }
}
