using GhaylStack.Modules.Catalog.Contracts.Dtos;
using Mediator;

namespace GhaylStack.Modules.Catalog.Contracts.v1.Brands;

public sealed record GetBrandByIdQuery(Guid BrandId) : IQuery<BrandDto>;
