using GhaylStack.Modules.Catalog.Contracts.Dtos;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.AddProductImage;
using GhaylStack.Modules.Catalog.Data;
using Mediator;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.AddProductImage;

public sealed class AddProductImageCommandHandler(CatalogDbContext dbContext)
    : ICommandHandler<AddProductImageCommand, ProductImageDto>
{
    public async ValueTask<ProductImageDto> Handle(AddProductImageCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var product = await dbContext.WithImagesAsync(command.ProductId, cancellationToken).ConfigureAwait(false);
        var image = product.AddImage(command.FileAssetId, command.Url);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ProductMappings.MapImage(image);
    }
}
