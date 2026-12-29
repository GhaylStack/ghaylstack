using GhaylStack.Modules.Catalog.Contracts.v1.Products;
using GhaylStack.Modules.Catalog.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.DeleteProduct;

public sealed class DeleteProductCommandHandler(CatalogDbContext dbContext)
    : ICommandHandler<DeleteProductCommand, Unit>
{
    public async ValueTask<Unit> Handle(DeleteProductCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        // Avoid enrolling image rows in cascade deletion when archiving their owner.
        var product = await dbContext.Products.IgnoreAutoIncludes()
            .RequiredAsync(command.ProductId, cancellationToken).ConfigureAwait(false);
        // A previous operation may already have tracked the image collection.
        // Let the soft-delete hook convert the owner before EF cascades its removal.
        var tracker = dbContext.ChangeTracker;
        var timing = tracker.CascadeDeleteTiming;
        try
        {
            if (timing == CascadeTiming.Immediate)
            {
                tracker.CascadeDeleteTiming = CascadeTiming.OnSaveChanges;
            }

            dbContext.Products.Remove(product);
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            tracker.CascadeDeleteTiming = timing;
        }

        return Unit.Value;
    }
}
