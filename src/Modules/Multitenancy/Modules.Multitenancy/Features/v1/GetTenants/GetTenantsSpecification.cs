using System.Linq.Expressions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenants;

namespace GhaylStack.Modules.Multitenancy.Features.v1.GetTenants;

internal sealed class GetTenantsSpecification : Specification<AppTenantInfo, TenantDto>
{
    private static readonly Dictionary<string, Expression<Func<AppTenantInfo, object>>> SortColumns =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [nameof(TenantDto.Id)] = tenant => tenant.Id,
            [nameof(TenantDto.Name)] = tenant => tenant.Name!,
            [nameof(TenantDto.AdminEmail)] = tenant => tenant.AdminEmail,
            [nameof(TenantDto.ConnectionString)] = tenant => tenant.ConnectionString,
            [nameof(TenantDto.Issuer)] = tenant => tenant.Issuer!,
            [nameof(TenantDto.ValidUpto)] = tenant => tenant.ValidUpto,
            [nameof(TenantDto.IsActive)] = tenant => tenant.IsActive
        };

    private static readonly Expression<Func<AppTenantInfo, TenantDto>> CatalogProjection =
        static tenant => new TenantDto
        {
            Id = tenant.Id,
            // An unnamed tenant retains its null name in the catalog.
            Name = tenant.Name!,
            AdminEmail = tenant.AdminEmail,
            IsActive = tenant.IsActive,
            ValidUpto = tenant.ValidUpto,
            Issuer = tenant.Issuer,
            // TenantService removes connection data before materializing a public page.
            ConnectionString = tenant.ConnectionString
        };

    public GetTenantsSpecification(GetTenantsQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        AsNoTrackingQuery();
        ApplySortingOverride(query.Sort, OrderByNameAndId, SortColumns);
        Select(CatalogProjection);
    }

    private void OrderByNameAndId()
    {
        OrderBy(SortColumns[nameof(TenantDto.Name)]);
        ThenBy(SortColumns[nameof(TenantDto.Id)]);
    }
}
