using GhaylStack.Modules.Catalog.Contracts.v1.Brands;
using GhaylStack.Modules.Catalog.Data;
using Mediator;

namespace GhaylStack.Modules.Catalog.Features.v1.Brands.DeleteBrand;

public sealed class DeleteBrandCommandHandler(CatalogDbContext dbContext)
    : ICommandHandler<DeleteBrandCommand, Unit>
{
    public async ValueTask<Unit> Handle(DeleteBrandCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var brand = await dbContext.Brands.RequireBrandAsync(command.BrandId, cancellationToken).ConfigureAwait(false);
        dbContext.Brands.Remove(brand);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
