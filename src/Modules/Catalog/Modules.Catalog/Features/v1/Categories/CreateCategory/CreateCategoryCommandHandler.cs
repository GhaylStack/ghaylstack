using GhaylStack.Modules.Catalog.Contracts.v1.Categories;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Domain;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.CreateCategory;

public sealed class CreateCategoryCommandHandler(CatalogDbContext dbContext)
    : ICommandHandler<CreateCategoryCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateCategoryCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return await dbContext.ChangeHierarchyAsync(token => AddAsync(command, token), cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<Guid> AddAsync(CreateCategoryCommand command, CancellationToken cancellationToken)
    {
        if (command.ParentCategoryId is Guid parentId
            && !await dbContext.Categories.AnyAsync(c => c.Id == parentId, cancellationToken).ConfigureAwait(false))
        {
            throw CategoryChanges.MissingParent(parentId);
        }

        var category = Category.Create(command.Name, command.Description, command.ParentCategoryId);
        if (await dbContext.Categories.AnyAsync(c => c.Slug == category.Slug, cancellationToken).ConfigureAwait(false))
        {
            throw CatalogErrors.CategoryNameAlreadyExists(command.Name);
        }

        dbContext.Categories.Add(category);
        return category.Id;
    }
}
