using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenants;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Multitenancy.Features.v1.GetTenants;

public sealed class GetTenantsQueryValidator : AbstractValidator<GetTenantsQuery>
{
    public GetTenantsQueryValidator(IStringLocalizer<SharedResources> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        const int lastPage = 1_000_000;

        RuleFor(static query => query.PageNumber)
            .InclusiveBetween(1, lastPage)
            .WithMessage(_ => localizer["Validation.PageNumberRange", lastPage]);
        RuleFor(static query => query.PageSize)
            .InclusiveBetween(1, 100)
            .WithMessage(_ => localizer["Validation.PageSizeRange"]);
        RuleFor(static query => query.Sort)
            .MaximumLength(200)
            .WithMessage(_ => localizer["Validation.SortMaxLength"]);
    }
}
