using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Products;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.UpdateProduct;

public sealed class UpdateProductCommandValidator : AbstractValidator<UpdateProductCommand>
{
    public UpdateProductCommandValidator()
    {
        RuleFor(product => product.ProductId).NotEmpty();
        this.CheckProduct(
            product => product.Name,
            product => product.Description,
            product => product.BrandId,
            product => product.CategoryId);
    }
}
