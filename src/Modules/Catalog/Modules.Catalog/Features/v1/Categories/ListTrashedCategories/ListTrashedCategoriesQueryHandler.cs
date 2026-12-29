using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Catalog.Contracts.Dtos;
using GhaylStack.Modules.Catalog.Contracts.v1.Categories;
using GhaylStack.Modules.Catalog.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.ListTrashedCategories;

public sealed class ListTrashedCategoriesQueryHandler(CatalogDbContext dbContext)
    : IQueryHandler<ListTrashedCategoriesQuery, PagedResponse<CategoryDto>>
{
    public async ValueTask<PagedResponse<CategoryDto>> Handle(ListTrashedCategoriesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return await dbContext.Categories.AsNoTracking()
            .IgnoreQueryFilters([QueryFilters.SoftDelete])
            .Where(category => category.IsDeleted)
            .OrderByDescending(category => category.DeletedOnUtc)
            .ReadPageAsync(query.PageNumber, query.PageSize, 20, TaxonomyQueries.MapCategory, cancellationToken)
            .ConfigureAwait(false);
    }
}
