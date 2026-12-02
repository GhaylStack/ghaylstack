using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using Mediator;

namespace GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenantStatus;

public sealed record GetTenantStatusQuery(string TenantId) : IQuery<TenantStatusDto>;