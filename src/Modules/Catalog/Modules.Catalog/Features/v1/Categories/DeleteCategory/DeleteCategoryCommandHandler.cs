using GhaylStack.Modules.Catalog.Contracts.v1.Categories;
using GhaylStack.Modules.Catalog.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.DeleteCategory;

public sealed class DeleteCategoryCommandHandler(CatalogDbContext dbContext)
    : ICommandHandler<DeleteCategoryCommand, Unit>
{
    public async ValueTask<Unit> Handle(DeleteCategoryCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return await dbContext.ChangeHierarchyAsync(token => RemoveAsync(command.CategoryId, token), cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<Unit> RemoveAsync(Guid id, CancellationToken cancellationToken)
    {
        var category = await dbContext.Categories.RequireCategoryAsync(id, cancellationToken).ConfigureAwait(false);
        var hasChildren = await dbContext.Categories.AnyAsync(c => c.ParentCategoryId == id, cancellationToken)
            .ConfigureAwait(false);
        if (hasChildren)
        {
            throw CatalogErrors.CategoryHasChildren();
        }

        dbContext.Categories.Remove(category);
        return Unit.Value;
    }
}
