using System.Linq.Expressions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenants;

namespace GhaylStack.Modules.Multitenancy.Features.v1.GetTenants;

internal sealed class GetTenantsSpecification : Specification<AppTenantInfo, TenantDto>
{
    private static readonly Dictionary<string, Expression<Func<AppTenantInfo, object>>> SortFields =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [nameof(TenantDto.Id)] = t => t.Id!,
            [nameof(TenantDto.Name)] = t => t.Name!,
            [nameof(TenantDto.AdminEmail)] = t => t.AdminEmail!,
            [nameof(TenantDto.ConnectionString)] = t => t.ConnectionString!,
            [nameof(TenantDto.Issuer)] = t => t.Issuer!,
            [nameof(TenantDto.ValidUpto)] = t => t.ValidUpto,
            [nameof(TenantDto.IsActive)] = t => t.IsActive
        };

    public GetTenantsSpecification(GetTenantsQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        AsNoTrackingQuery();

        // Only the service may consume this projection. It removes the connection string before returning pages.
        Select(tenant => new TenantDto
        {
            Id = tenant.Id!,
            Name = tenant.Name!,
            AdminEmail = tenant.AdminEmail,
            ConnectionString = tenant.ConnectionString,
            Issuer = tenant.Issuer,
            ValidUpto = tenant.ValidUpto,
            IsActive = tenant.IsActive
        });

        ApplySortingOverride(query.Sort, OrderByName, SortFields);
    }

    private void OrderByName()
    {
        OrderBy(tenant => tenant.Name!);
        ThenBy(tenant => tenant.Id!);
    }
}
