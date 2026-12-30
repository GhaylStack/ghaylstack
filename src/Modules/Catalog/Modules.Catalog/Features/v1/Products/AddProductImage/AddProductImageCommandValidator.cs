using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.AddProductImage;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.AddProductImage;

public sealed class AddProductImageCommandValidator : AbstractValidator<AddProductImageCommand>
{
    public AddProductImageCommandValidator()
    {
        RuleFor(command => command.ProductId).NotEmpty();
        this.RequireText(command => command.Url, maxLength: 2048);
    }
}
