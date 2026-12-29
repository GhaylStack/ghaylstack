using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.AddUsersToGroup;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Groups.AddUsersToGroup;

public sealed class AddUsersToGroupCommandValidator : AbstractValidator<AddUsersToGroupCommand>
{
    public AddUsersToGroupCommandValidator(IStringLocalizer<SharedResources> localizer)
    {
        RuleFor(membership => membership.GroupId).RequireGroupId(localizer);
        RuleFor(membership => membership.UserIds)
            .NotEmpty().WithMessage(_ => localizer["Validation.AtLeastOneUserIdRequired"])
            .Must(ids => ids is null || !ids.Any(string.IsNullOrWhiteSpace))
            .WithMessage(_ => localizer["Validation.UserIdsNotEmptyOrWhitespace"]);
    }
}
