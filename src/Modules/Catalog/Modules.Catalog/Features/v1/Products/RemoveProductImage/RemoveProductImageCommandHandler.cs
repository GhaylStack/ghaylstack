using GhaylStack.Modules.Catalog.Contracts.v1.Products.RemoveProductImage;
using GhaylStack.Modules.Catalog.Data;
using Mediator;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.RemoveProductImage;

public sealed class RemoveProductImageCommandHandler(CatalogDbContext dbContext)
    : ICommandHandler<RemoveProductImageCommand, Unit>
{
    public async ValueTask<Unit> Handle(RemoveProductImageCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var product = await dbContext.WithImagesAsync(command.ProductId, cancellationToken).ConfigureAwait(false);
        product.RequireImage(command.ImageId);
        product.RemoveImage(command.ImageId);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
