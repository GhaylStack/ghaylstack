using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.SetProductThumbnail;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.SetProductThumbnail;

public sealed class SetProductThumbnailCommandValidator : AbstractValidator<SetProductThumbnailCommand>
{
    public SetProductThumbnailCommandValidator()
    {
        this.RequireProductImage(command => command.ProductId, command => command.ImageId);
    }
}
