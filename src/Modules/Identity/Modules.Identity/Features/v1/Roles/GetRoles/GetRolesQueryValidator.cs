using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.GetRoles;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Roles.GetRoles;

public sealed class GetRolesQueryValidator : AbstractValidator<GetRolesQuery>
{
    public GetRolesQueryValidator(IStringLocalizer<SharedResources> localizer)
    {
        RuleFor(roles => roles.PageNumber)
            .GreaterThanOrEqualTo(1)
            .WithMessage(_ => localizer["Validation.PageNumberMinimum"]);
        RuleFor(roles => roles.PageSize)
            .GreaterThanOrEqualTo(1)
            .WithMessage(_ => localizer["Validation.PageSizeMinimum"]);
    }
}
