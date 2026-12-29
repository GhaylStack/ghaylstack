using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Catalog.Contracts.v1.Products;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Domain;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.CreateProduct;

public sealed class CreateProductCommandHandler(CatalogDbContext dbContext)
    : ICommandHandler<CreateProductCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateProductCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        await dbContext.RequireReferencesAsync(command.BrandId, command.CategoryId, null, cancellationToken)
            .ConfigureAwait(false);
        var price = new Money(command.PriceAmount, command.PriceCurrency);
        var product = Product.Create(command.Sku, command.Name, command.Description,
            command.BrandId, command.CategoryId, price, command.Stock);

        if (await dbContext.Products.AnyAsync(p => p.Sku == product.Sku, cancellationToken).ConfigureAwait(false))
        {
            throw CatalogErrors.Conflict("Catalog.ProductSkuAlreadyExists",
                $"A product with SKU '{command.Sku}' already exists.", command.Sku);
        }

        if (await dbContext.Products.AnyAsync(p => p.Slug == product.Slug, cancellationToken).ConfigureAwait(false))
        {
            throw CatalogErrors.Conflict("Catalog.ProductNameAlreadyExists",
                $"A product with name '{command.Name}' already exists.", command.Name);
        }

        dbContext.Products.Add(product);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return product.Id;
    }
}
