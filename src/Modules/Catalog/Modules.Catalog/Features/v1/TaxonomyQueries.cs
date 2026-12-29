using System.Linq.Expressions;
using GhaylStack.Modules.Catalog.Contracts.Dtos;
using GhaylStack.Modules.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1;

internal static class TaxonomyQueries
{
    internal static async Task<Brand> RequireBrandAsync(
        this IQueryable<Brand> rows, Guid id, CancellationToken cancellationToken) =>
        await rows.SingleOrDefaultAsync(brand => brand.Id == id, cancellationToken).ConfigureAwait(false)
            ?? throw CatalogErrors.MissingBrand(id);

    internal static async Task<Category> RequireCategoryAsync(
        this IQueryable<Category> rows, Guid id, CancellationToken cancellationToken) =>
        await rows.SingleOrDefaultAsync(category => category.Id == id, cancellationToken).ConfigureAwait(false)
            ?? throw CatalogErrors.MissingCategory(id);

    internal static BrandDto MapBrand(Brand brand) =>
        new(brand.Id, brand.Name, brand.Slug, brand.Description, brand.LogoUrl,
            brand.CreatedAtUtc, brand.UpdatedAtUtc, brand.DeletedOnUtc, brand.DeletedBy);

    internal static CategoryDto MapCategory(Category category) =>
        new(category.Id, category.Name, category.Slug, category.Description, category.ParentCategoryId,
            category.CreatedAtUtc, category.UpdatedAtUtc, category.DeletedOnUtc, category.DeletedBy);

    internal static IOrderedQueryable<T> OrderLabels<T>(
        this IQueryable<T> rows,
        string? sortBy,
        string? sortDir,
        Expression<Func<T, string>> name,
        Expression<Func<T, string>> slug,
        Expression<Func<T, DateTime>> created)
    {
        var descending = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        return sortBy?.ToUpperInvariant() switch
        {
            "SLUG" => rows.Sort(slug, descending),
            "CREATEDATUTC" or "CREATED" => rows.Sort(created, descending),
            _ => rows.Sort(name, descending)
        };
    }
}
