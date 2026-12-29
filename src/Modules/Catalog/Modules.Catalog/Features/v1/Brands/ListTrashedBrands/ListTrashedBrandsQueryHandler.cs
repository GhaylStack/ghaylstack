using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Catalog.Contracts.Dtos;
using GhaylStack.Modules.Catalog.Contracts.v1.Brands;
using GhaylStack.Modules.Catalog.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Brands.ListTrashedBrands;

public sealed class ListTrashedBrandsQueryHandler(CatalogDbContext dbContext)
    : IQueryHandler<ListTrashedBrandsQuery, PagedResponse<BrandDto>>
{
    public async ValueTask<PagedResponse<BrandDto>> Handle(ListTrashedBrandsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return await dbContext.Brands.AsNoTracking()
            .IgnoreQueryFilters([QueryFilters.SoftDelete])
            .Where(brand => brand.IsDeleted)
            .OrderByDescending(brand => brand.DeletedOnUtc)
            .ReadPageAsync(query.PageNumber, query.PageSize, 20, TaxonomyQueries.MapBrand, cancellationToken)
            .ConfigureAwait(false);
    }
}
