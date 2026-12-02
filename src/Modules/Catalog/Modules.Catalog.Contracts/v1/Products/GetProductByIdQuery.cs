using GhaylStack.Modules.Catalog.Contracts.Dtos;
using Mediator;

namespace GhaylStack.Modules.Catalog.Contracts.v1.Products;

public sealed record GetProductByIdQuery(Guid ProductId) : IQuery<ProductDto>;
