using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.SetProductThumbnail;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.SetProductThumbnail;

public sealed class SetProductThumbnailCommandValidator : AbstractValidator<SetProductThumbnailCommand>
{
    public SetProductThumbnailCommandValidator()
    {
        RuleFor(static command => command.ProductId).NotEmpty();
        RuleFor(static command => command.ImageId).NotEmpty();
    }
}
