using FluentValidation;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.ReorderProductImages;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.ReorderProductImages;

public sealed class ReorderProductImagesCommandValidator : AbstractValidator<ReorderProductImagesCommand>
{
    public ReorderProductImagesCommandValidator()
    {
        RuleFor(command => command.ProductId).NotEmpty();
        RuleFor(command => command.OrderedImageIds).NotNull();
    }
}
