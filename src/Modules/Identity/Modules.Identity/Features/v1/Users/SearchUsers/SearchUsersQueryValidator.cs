using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Web.Validation;
using GhaylStack.Modules.Identity.Contracts.v1.Users.SearchUsers;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Users.SearchUsers;

public sealed class SearchUsersQueryValidator : AbstractValidator<SearchUsersQuery>
{
    public SearchUsersQueryValidator(IStringLocalizer<SharedResources> localizer)
    {
        Include(new PagedQueryValidator<SearchUsersQuery>(localizer));
        RuleFor(filter => filter.Search).MaximumLength(200);
        RuleFor(filter => filter.RoleId).MaximumLength(450);
    }
}
