using FluentValidation;
using GhaylStack.Modules.Organizations.Contracts.v1;
using GhaylStack.Modules.Organizations.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Organizations.Features.v1.SearchUnits;

public sealed class SearchUnitsQueryValidator : AbstractValidator<SearchUnitsQuery>
{
    public SearchUnitsQueryValidator(IStringLocalizer<OrganizationsResources> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        RuleFor(x => x.PageNumber).InclusiveBetween(1, 1000000).WithName(localizer["Organizations.Field.PageNumber"]);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 200).WithName(localizer["Organizations.Field.PageSize"]);
        RuleFor(x => x.Search).MaximumLength(160).WithName(localizer["Organizations.Field.Search"]);
    }
}
