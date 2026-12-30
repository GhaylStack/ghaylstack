using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Permissions.GetPermissionCatalog;
using Mediator;
using System.Runtime.CompilerServices;

namespace GhaylStack.Modules.Identity.Features.v1.Permissions.GetPermissionCatalog;

public sealed class GetPermissionCatalogQueryHandler(IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    : IQueryHandler<GetPermissionCatalogQuery, IReadOnlyList<PermissionCatalogEntryDto>>
{
    // The registry publishes a new list on change. Tie both views to that list's lifetime.
    private static readonly ConditionalWeakTable<IReadOnlyList<GhaylPermission>, CatalogViews> Catalogs = new();

    public ValueTask<IReadOnlyList<PermissionCatalogEntryDto>> Handle(
        GetPermissionCatalogQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        string? tenantId = tenantAccessor.MultiTenantContext.TenantInfo?.Id;
        bool isRoot = string.Equals(tenantId, MultitenancyConstants.Root.Id, StringComparison.Ordinal);
        CatalogViews views = Catalogs.GetValue(PermissionConstants.All, Project);
        return ValueTask.FromResult(isRoot ? views.Root : views.Ordinary);
    }

    private static CatalogViews Project(IReadOnlyList<GhaylPermission> permissions)
    {
        List<PermissionCatalogEntryDto> ordinary = [];
        List<PermissionCatalogEntryDto> rootOnly = [];
        foreach (GhaylPermission permission in permissions)
        {
            List<PermissionCatalogEntryDto> audience = permission.IsRoot ? rootOnly : ordinary;
            string name = permission.Name;
            audience.Add(new PermissionCatalogEntryDto(
                name,
                V1PermissionLabels.Resolve(name, permission.Description),
                permission.Resource,
                permission.Action,
                permission.IsBasic,
                permission.IsRoot));
        }

        return new CatalogViews(
            ordinary.AsReadOnly(),
            Array.AsReadOnly<PermissionCatalogEntryDto>([.. ordinary, .. rootOnly]));
    }

    private sealed record CatalogViews(
        IReadOnlyList<PermissionCatalogEntryDto> Ordinary,
        IReadOnlyList<PermissionCatalogEntryDto> Root);
}
