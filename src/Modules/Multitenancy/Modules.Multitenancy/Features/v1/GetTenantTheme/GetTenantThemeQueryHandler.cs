using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenantTheme;
using Mediator;

namespace GhaylStack.Modules.Multitenancy.Features.v1.GetTenantTheme;

public sealed class GetTenantThemeQueryHandler(ITenantThemeService themeService)
    : IQueryHandler<GetTenantThemeQuery, TenantThemeDto>
{
    public ValueTask<TenantThemeDto> Handle(GetTenantThemeQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();
        return new ValueTask<TenantThemeDto>(themeService.GetCurrentTenantThemeAsync(cancellationToken));
    }
}
