using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Products;
using GhaylStack.Modules.Catalog.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.AdjustProductStock;

public sealed class AdjustProductStockCommandValidator : AbstractValidator<AdjustProductStockCommand>
{
    public AdjustProductStockCommandValidator(IStringLocalizer<CatalogResources> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(static command => command.ProductId).NotEmpty();
        RuleFor(static command => command.Delta)
            .NotEqual(0)
            .WithMessage(_ => localizer["Validation.DeltaNonZero"]);
    }
}
