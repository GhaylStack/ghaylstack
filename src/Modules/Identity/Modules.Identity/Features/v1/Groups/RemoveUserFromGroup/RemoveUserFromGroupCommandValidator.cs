using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.RemoveUserFromGroup;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Groups.RemoveUserFromGroup;

public sealed class RemoveUserFromGroupCommandValidator : AbstractValidator<RemoveUserFromGroupCommand>
{
    public RemoveUserFromGroupCommandValidator(IStringLocalizer<SharedResources> localizer)
    {
        RuleFor(membership => membership.GroupId).RequireGroupId(localizer);
        RuleFor(membership => membership.UserId).RequireUserId(localizer);
    }
}
