using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using Mediator;

namespace GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenantTheme;

public sealed record GetTenantThemeQuery : IQuery<TenantThemeDto>;