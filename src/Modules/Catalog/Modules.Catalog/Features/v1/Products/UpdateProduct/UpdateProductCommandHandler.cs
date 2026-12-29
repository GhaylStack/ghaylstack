using GhaylStack.Modules.Catalog.Contracts.v1.Products;
using GhaylStack.Modules.Catalog.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.UpdateProduct;

public sealed class UpdateProductCommandHandler(CatalogDbContext dbContext)
    : ICommandHandler<UpdateProductCommand, Guid>
{
    public async ValueTask<Guid> Handle(UpdateProductCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var product = await dbContext.Products.RequiredAsync(command.ProductId, cancellationToken).ConfigureAwait(false);
        await dbContext.RequireReferencesAsync(command.BrandId, command.CategoryId, product, cancellationToken)
            .ConfigureAwait(false);
        product.Update(command.Name, command.Description, command.BrandId, command.CategoryId, command.IsActive);
        var collision = await dbContext.Products.AnyAsync(
            p => p.Id != product.Id && p.Slug == product.Slug, cancellationToken).ConfigureAwait(false);
        if (collision)
        {
            throw CatalogErrors.Conflict("Catalog.AnotherProductNameAlreadyExists",
                $"Another product with name '{command.Name}' already exists.", command.Name);
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return product.Id;
    }
}
