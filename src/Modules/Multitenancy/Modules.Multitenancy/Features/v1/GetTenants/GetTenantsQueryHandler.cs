using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenants;
using Mediator;

namespace GhaylStack.Modules.Multitenancy.Features.v1.GetTenants;

public sealed class GetTenantsQueryHandler(ITenantService tenantService)
    : IQueryHandler<GetTenantsQuery, PagedResponse<TenantDto>>
{
    public async ValueTask<PagedResponse<TenantDto>> Handle(GetTenantsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var page = await tenantService.GetAllAsync(query, cancellationToken).ConfigureAwait(false);
        if (!page.Items.Any(tenant => !string.IsNullOrEmpty(tenant.ConnectionString)))
        {
            return page;
        }

        // A service may reuse these rows. Keep the catalog intact and project only public data.
        return new PagedResponse<TenantDto>
        {
            PageNumber = page.PageNumber,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount,
            TotalPages = page.TotalPages,
            Items = page.Items.Select(ToPublicTenant).ToArray()
        };
    }

    private static TenantDto ToPublicTenant(TenantDto tenant) => new()
    {
        Id = tenant.Id,
        Name = tenant.Name,
        AdminEmail = tenant.AdminEmail,
        IsActive = tenant.IsActive,
        ValidUpto = tenant.ValidUpto,
        Issuer = tenant.Issuer,
        ConnectionString = null
    };
}
