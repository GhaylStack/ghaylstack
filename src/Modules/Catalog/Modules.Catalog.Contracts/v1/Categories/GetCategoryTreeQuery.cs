using GhaylStack.Modules.Catalog.Contracts.Dtos;
using Mediator;

namespace GhaylStack.Modules.Catalog.Contracts.v1.Categories;

public sealed record GetCategoryTreeQuery : IQuery<IReadOnlyList<CategoryTreeNodeDto>>;
