using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.AddProductImage;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.AddProductImage;

public sealed class AddProductImageCommandValidator : AbstractValidator<AddProductImageCommand>
{
    public AddProductImageCommandValidator()
    {
        RuleFor(static command => command.ProductId).NotEmpty();
        RuleFor(static command => command.Url)
            .NotEmpty()
            .MaximumLength(2048);
    }
}
