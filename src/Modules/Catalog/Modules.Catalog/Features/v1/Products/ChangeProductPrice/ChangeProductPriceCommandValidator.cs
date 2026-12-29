using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Products;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.ChangeProductPrice;

public sealed class ChangeProductPriceCommandValidator : AbstractValidator<ChangeProductPriceCommand>
{
    public ChangeProductPriceCommandValidator()
    {
        RuleFor(change => change.ProductId).NotEmpty();
        this.CheckPrice(change => change.Amount, change => change.Currency);
    }
}
