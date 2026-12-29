using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Products;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.CreateProduct;

public sealed class CreateProductCommandValidator : AbstractValidator<CreateProductCommand>
{
    public CreateProductCommandValidator()
    {
        RuleFor(product => product.Sku).NotEmpty().MaximumLength(64);
        this.CheckProduct(
            product => product.Name,
            product => product.Description,
            product => product.BrandId,
            product => product.CategoryId);
        this.CheckPrice(product => product.PriceAmount, product => product.PriceCurrency);
        RuleFor(product => product.Stock).GreaterThanOrEqualTo(0);
    }
}
