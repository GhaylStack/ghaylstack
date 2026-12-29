using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Catalog.Contracts.Dtos;
using GhaylStack.Modules.Catalog.Contracts.v1.Brands;
using GhaylStack.Modules.Catalog.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Brands.SearchBrands;

public sealed class SearchBrandsQueryHandler(CatalogDbContext dbContext)
    : IQueryHandler<SearchBrandsQuery, PagedResponse<BrandDto>>
{
    public async ValueTask<PagedResponse<BrandDto>> Handle(SearchBrandsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var brands = dbContext.Brands.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{query.Search.Trim()}%";
            brands = brands.Where(b => EF.Functions.ILike(b.Name, pattern) || EF.Functions.ILike(b.Slug, pattern));
        }

        return await brands.OrderLabels(query.SortBy, query.SortDir, b => b.Name, b => b.Slug, b => b.CreatedAtUtc)
            .ReadPageAsync(query.PageNumber, query.PageSize, 20, TaxonomyQueries.MapBrand, cancellationToken)
            .ConfigureAwait(false);
    }
}
