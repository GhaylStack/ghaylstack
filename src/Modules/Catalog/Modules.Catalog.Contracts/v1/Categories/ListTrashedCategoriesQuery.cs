using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Catalog.Contracts.Dtos;
using Mediator;

namespace GhaylStack.Modules.Catalog.Contracts.v1.Categories;

public sealed record ListTrashedCategoriesQuery(int PageNumber = 1, int PageSize = 20)
    : IQuery<PagedResponse<CategoryDto>>;
