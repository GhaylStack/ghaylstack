using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.RemoveProductImage;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.RemoveProductImage;

public sealed class RemoveProductImageCommandValidator : AbstractValidator<RemoveProductImageCommand>
{
    public RemoveProductImageCommandValidator()
    {
        RuleFor(static command => command.ProductId).NotEmpty();
        RuleFor(static command => command.ImageId).NotEmpty();
    }
}
