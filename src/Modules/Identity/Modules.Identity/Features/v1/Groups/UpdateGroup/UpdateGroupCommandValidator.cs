using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.UpdateGroup;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Groups.UpdateGroup;

public sealed class UpdateGroupCommandValidator : AbstractValidator<UpdateGroupCommand>
{
    public UpdateGroupCommandValidator(IStringLocalizer<SharedResources> localizer)
    {
        RuleFor(group => group.Id).RequireGroupId(localizer);
        this.CheckGroupDetails(localizer, group => group.Name, group => group.Description);
    }
}
