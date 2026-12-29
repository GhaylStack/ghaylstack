using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Framework.Web.Validation;

/// <summary>Checks optional paging and sort inputs in the culture of the current request.</summary>
public sealed class PagedQueryValidator<T> : AbstractValidator<T>
    where T : IPagedQuery
{
    public const int MaxPageNumber = 1_000_000;

    public PagedQueryValidator(IStringLocalizer<SharedResources> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(query => query.PageNumber)
            .InclusiveBetween(1, MaxPageNumber)
            .WithMessage(_ => localizer["Validation.PageNumberRange", MaxPageNumber]);

        RuleFor(query => query.PageSize)
            .InclusiveBetween(1, 100)
            .WithMessage(_ => localizer["Validation.PageSizeRange"]);

        RuleFor(query => query.Sort)
            .MaximumLength(200)
            .WithMessage(_ => localizer["Validation.SortMaxLength"]);
    }
}
