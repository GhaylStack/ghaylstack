using GhaylStack.Modules.Catalog.Contracts.Dtos;
using GhaylStack.Modules.Catalog.Contracts.v1.Products;
using GhaylStack.Modules.Catalog.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.GetProductById;

public sealed class GetProductByIdQueryHandler(CatalogDbContext dbContext)
    : IQueryHandler<GetProductByIdQuery, ProductDto>
{
    public async ValueTask<ProductDto> Handle(GetProductByIdQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var product = await dbContext.Products.AsNoTracking().Include(p => p.Images)
            .RequiredAsync(query.ProductId, cancellationToken).ConfigureAwait(false);
        return product.ToDto();
    }
}
