using GhaylStack.Modules.Catalog.Contracts.v1.Categories;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Domain;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.UpdateCategory;

public sealed class UpdateCategoryCommandHandler(CatalogDbContext dbContext)
    : ICommandHandler<UpdateCategoryCommand, Guid>
{
    public async ValueTask<Guid> Handle(UpdateCategoryCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return await dbContext.ChangeHierarchyAsync(token => EditAsync(command, token), cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<Guid> EditAsync(UpdateCategoryCommand command, CancellationToken cancellationToken)
    {
        var category = await dbContext.Categories.RequireCategoryAsync(command.CategoryId, cancellationToken)
            .ConfigureAwait(false);
        if (command.ParentCategoryId is Guid parentId)
        {
            await CheckAncestryAsync(category.Id, parentId, cancellationToken).ConfigureAwait(false);
        }

        var slug = CatalogName.Normalize(command.Name).Slug;
        var taken = await dbContext.Categories.AnyAsync(
            c => c.Id != category.Id && c.Slug == slug, cancellationToken).ConfigureAwait(false);
        if (taken)
        {
            throw CatalogErrors.AnotherCategoryNameAlreadyExists(command.Name);
        }

        category.Update(command.Name, command.Description, command.ParentCategoryId);
        return category.Id;
    }

    private async Task CheckAncestryAsync(Guid target, Guid parent, CancellationToken cancellationToken)
    {
        if (parent == target)
        {
            throw CategoryChanges.SelfParent();
        }

        var visited = new HashSet<Guid> { target };
        Guid? current = parent;
        while (current is Guid id)
        {
            if (!visited.Add(id))
            {
                throw CategoryChanges.ParentCycle();
            }

            var link = await dbContext.Categories.AsNoTracking().Where(c => c.Id == id)
                .Select(c => new { c.ParentCategoryId })
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

            // The new edge must stay in scope. An older, unreachable ancestor
            // above the proposed parent ends traversal without revealing that row.
            if (link == null && id == parent)
            {
                throw CategoryChanges.MissingParent(parent);
            }

            current = link?.ParentCategoryId;
        }
    }
}
