using System.Linq.Expressions;
using FluentValidation;

namespace GhaylStack.Modules.Catalog.Features.v1;

internal static class CatalogRules
{
    internal static void CheckListing<T>(
        this AbstractValidator<T> listing,
        Expression<Func<T, string>> name,
        Expression<Func<T, string?>> description)
    {
        listing.RuleFor(name).NotEmpty().MaximumLength(128);
        listing.RuleFor(description).MaximumLength(1024);
    }

    internal static void CheckProduct<T>(
        this AbstractValidator<T> product,
        Expression<Func<T, string>> name,
        Expression<Func<T, string?>> description,
        Expression<Func<T, Guid>> brand,
        Expression<Func<T, Guid>> category)
    {
        product.RuleFor(name).NotEmpty().MaximumLength(200);
        product.RuleFor(description).MaximumLength(4000);
        product.RuleFor(brand).NotEmpty();
        product.RuleFor(category).NotEmpty();
    }

    internal static void CheckPrice<T>(
        this AbstractValidator<T> product,
        Expression<Func<T, decimal>> amount,
        Expression<Func<T, string>> currency)
    {
        product.RuleFor(amount).GreaterThanOrEqualTo(decimal.Zero);
        product.RuleFor(currency).NotEmpty().Length(3);
    }
}
