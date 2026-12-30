using System.Linq.Expressions;
using FluentValidation;

namespace GhaylStack.Modules.Catalog.Features.v1;

internal static class CatalogInputRules
{
    internal static void RequireText<T>(
        this AbstractValidator<T> validator,
        Expression<Func<T, string>> field,
        int maxLength)
    {
        validator.RuleFor(field)
            .NotEmpty()
            .MaximumLength(maxLength);
    }

    internal static void RequireProductImage<T>(
        this AbstractValidator<T> validator,
        Expression<Func<T, Guid>> productId,
        Expression<Func<T, Guid>> imageId)
    {
        validator.RuleFor(productId).NotEmpty();
        validator.RuleFor(imageId).NotEmpty();
    }
}
