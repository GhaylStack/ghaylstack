using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Catalog.Contracts.Dtos;
using GhaylStack.Modules.Catalog.Contracts.v1.Categories;
using GhaylStack.Modules.Catalog.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.SearchCategories;

public sealed class SearchCategoriesQueryHandler(CatalogDbContext dbContext)
    : IQueryHandler<SearchCategoriesQuery, PagedResponse<CategoryDto>>
{
    public async ValueTask<PagedResponse<CategoryDto>> Handle(SearchCategoriesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var categories = dbContext.Categories.AsNoTracking();
        if (query.ParentCategoryId is Guid parentId)
        {
            categories = categories.Where(c => c.ParentCategoryId == parentId);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{query.Search.Trim()}%";
            categories = categories.Where(c => EF.Functions.ILike(c.Name, pattern) || EF.Functions.ILike(c.Slug, pattern));
        }

        return await categories.OrderLabels(query.SortBy, query.SortDir, c => c.Name, c => c.Slug, c => c.CreatedAtUtc)
            .ReadPageAsync(query.PageNumber, query.PageSize, 50, TaxonomyQueries.MapCategory, cancellationToken)
            .ConfigureAwait(false);
    }
}
