using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Catalog.Contracts.Dtos;
using GhaylStack.Modules.Catalog.Contracts.v1.Products;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Domain;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.SearchProducts;

public sealed class SearchProductsQueryHandler(CatalogDbContext dbContext)
    : IQueryHandler<SearchProductsQuery, PagedResponse<ProductDto>>
{
    public async ValueTask<PagedResponse<ProductDto>> Handle(SearchProductsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var products = dbContext.Products.AsNoTracking();
        if (query.BrandId is Guid brand)
        {
            products = products.Where(p => p.BrandId == brand);
        }

        if (query.CategoryId is Guid category)
        {
            products = products.Where(p => p.CategoryId == category);
        }

        if (query.IsActive is bool active)
        {
            products = products.Where(p => p.IsActive == active);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{query.Search.Trim()}%";
            products = products.Where(p => EF.Functions.ILike(p.Name, pattern)
                || EF.Functions.ILike(p.Sku, pattern) || EF.Functions.ILike(p.Slug, pattern));
        }

        return await Order(products.Include(p => p.Images), query)
            .ReadPageAsync(query.PageNumber, query.PageSize, 20, ProductMappings.ToDto, cancellationToken)
            .ConfigureAwait(false);
    }

    private static IOrderedQueryable<Product> Order(IQueryable<Product> rows, SearchProductsQuery query)
    {
        var descending = !string.Equals(query.SortDir, "asc", StringComparison.OrdinalIgnoreCase);
        return query.SortBy?.ToUpperInvariant() switch
        {
            "NAME" => rows.Sort(p => p.Name, descending),
            "SKU" => rows.Sort(p => p.Sku, descending),
            "STOCK" => rows.Sort(p => p.Stock, descending),
            "PRICE" => rows.Sort(p => p.Price.Amount, descending),
            _ => rows.Sort(p => p.CreatedAtUtc, descending)
        };
    }
}
