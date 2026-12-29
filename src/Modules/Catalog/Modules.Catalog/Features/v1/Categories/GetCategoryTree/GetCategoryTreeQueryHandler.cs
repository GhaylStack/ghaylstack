using GhaylStack.Modules.Catalog.Contracts.Dtos;
using GhaylStack.Modules.Catalog.Contracts.v1.Categories;
using GhaylStack.Modules.Catalog.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Categories.GetCategoryTree;

public sealed class GetCategoryTreeQueryHandler(CatalogDbContext dbContext)
    : IQueryHandler<GetCategoryTreeQuery, IReadOnlyList<CategoryTreeNodeDto>>
{
    public async ValueTask<IReadOnlyList<CategoryTreeNodeDto>> Handle(GetCategoryTreeQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var roots = new List<CategoryTreeNodeDto>();
        var children = new Dictionary<Guid, List<CategoryTreeNodeDto>>();
        var nodes = dbContext.Categories.AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.Slug, c.Description, c.ParentCategoryId });

        // Each list is shared with the node that owns it. Arrival order of parents
        // and children therefore does not matter, even in a very deep hierarchy.
        await foreach (var item in nodes.AsAsyncEnumerable().WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            var node = new CategoryTreeNodeDto(item.Id, item.Name, item.Slug, item.Description, ChildrenOf(item.Id));
            var siblings = item.ParentCategoryId is Guid parent ? ChildrenOf(parent) : roots;
            siblings.Add(node);
        }

        return roots;

        List<CategoryTreeNodeDto> ChildrenOf(Guid id)
        {
            if (!children.TryGetValue(id, out var list))
            {
                list = [];
                children.Add(id, list);
            }

            return list;
        }
    }
}
