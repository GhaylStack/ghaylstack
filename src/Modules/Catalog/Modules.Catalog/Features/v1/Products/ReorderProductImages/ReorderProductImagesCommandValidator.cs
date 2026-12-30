using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.ReorderProductImages;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.ReorderProductImages;

public sealed class ReorderProductImagesCommandValidator : AbstractValidator<ReorderProductImagesCommand>
{
    public ReorderProductImagesCommandValidator()
    {
        RuleFor(static command => command.ProductId).NotEmpty();
        RuleFor(static command => command.OrderedImageIds).NotNull();
    }
}
