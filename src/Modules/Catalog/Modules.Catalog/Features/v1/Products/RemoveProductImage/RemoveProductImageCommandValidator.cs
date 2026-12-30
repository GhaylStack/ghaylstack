using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.RemoveProductImage;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.RemoveProductImage;

public sealed class RemoveProductImageCommandValidator : AbstractValidator<RemoveProductImageCommand>
{
    public RemoveProductImageCommandValidator()
    {
        this.RequireProductImage(command => command.ProductId, command => command.ImageId);
    }
}
