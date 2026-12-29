using GhaylStack.Modules.Catalog.Contracts.v1.Products.SetProductThumbnail;
using GhaylStack.Modules.Catalog.Data;
using Mediator;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.SetProductThumbnail;

public sealed class SetProductThumbnailCommandHandler(CatalogDbContext dbContext)
    : ICommandHandler<SetProductThumbnailCommand, Unit>
{
    public async ValueTask<Unit> Handle(SetProductThumbnailCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var product = await dbContext.WithImagesAsync(command.ProductId, cancellationToken).ConfigureAwait(false);
        product.RequireImage(command.ImageId);
        product.SetThumbnail(command.ImageId);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
