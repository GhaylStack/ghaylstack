#nullable enable

using FluentValidation;
using GhaylStack.Framework.Web.Validation;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.ReorderProductImages;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.ReorderProductImages;

public sealed class ReorderProductImagesCommandValidator : AbstractValidator<ReorderProductImagesCommand>
{
    public ReorderProductImagesCommandValidator()
    {
        CommandFields.RequireId(this, static command => command.ProductId);
        RuleFor(static command => command.OrderedImageIds).NotNull();
    }
}
