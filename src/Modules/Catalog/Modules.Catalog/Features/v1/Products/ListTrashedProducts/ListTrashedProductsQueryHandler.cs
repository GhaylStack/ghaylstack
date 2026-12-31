using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Catalog.Contracts.Dtos;
using GhaylStack.Modules.Catalog.Contracts.v1.Products;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Features.v1;
using GhaylStack.Modules.Catalog.Features.v1.Products;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.ListTrashedProducts;

public sealed class ListTrashedProductsQueryHandler(CatalogDbContext dbContext)
    : IQueryHandler<ListTrashedProductsQuery, PagedResponse<ProductDto>>
{
    public async ValueTask<PagedResponse<ProductDto>> Handle(
        ListTrashedProductsQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var rows = dbContext.Products
            .IgnoreQueryFilters([QueryFilters.SoftDelete])
            .AsNoTracking()
            .Where(product => product.IsDeleted)
            .Include(product => product.Images)
            .OrderByDescending(product => product.DeletedOnUtc);

        return await rows.ReadPageAsync(
            query.PageNumber, query.PageSize, 20, ProductMappings.ToDto, cancellationToken);
    }
}
