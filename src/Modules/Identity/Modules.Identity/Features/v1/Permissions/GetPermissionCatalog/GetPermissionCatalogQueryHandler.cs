using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Permissions.GetPermissionCatalog;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Permissions.GetPermissionCatalog;

public sealed class GetPermissionCatalogQueryHandler
    : IQueryHandler<GetPermissionCatalogQuery, IReadOnlyList<PermissionCatalogEntryDto>>
{
    // One pair per published list. Obsolete publications can be collected independently.
    private static readonly ConditionalWeakTable<IReadOnlyList<GhaylPermission>, CatalogViews> Views = new();

    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenantAccessor;

    public GetPermissionCatalogQueryHandler(IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    {
        _tenantAccessor = tenantAccessor;
    }

    public ValueTask<IReadOnlyList<PermissionCatalogEntryDto>> Handle(
        GetPermissionCatalogQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var tenantId = _tenantAccessor.MultiTenantContext.TenantInfo?.Id;
        var isRoot = string.Equals(tenantId, MultitenancyConstants.Root.Id, StringComparison.Ordinal);
        var views = Views.GetValue(PermissionConstants.All, static permissions => new CatalogViews(permissions));
        return ValueTask.FromResult(isRoot ? views.Root : views.Ordinary);
    }

    private sealed class CatalogViews
    {
        public CatalogViews(IReadOnlyList<GhaylPermission> permissions)
        {
            var ordinary = new List<PermissionCatalogEntryDto>(permissions.Count);
            var rootOnly = new List<PermissionCatalogEntryDto>();

            foreach (var permission in permissions)
            {
                var name = permission.Name;
                var audience = permission.IsRoot ? rootOnly : ordinary;
                audience.Add(new PermissionCatalogEntryDto(
                    name,
                    V1PermissionLabels.Resolve(name, permission.Description),
                    permission.Resource,
                    permission.Action,
                    permission.IsBasic,
                    permission.IsRoot));
            }

            var root = new List<PermissionCatalogEntryDto>(permissions.Count);
            root.AddRange(ordinary);
            root.AddRange(rootOnly);

            Ordinary = ordinary.AsReadOnly();
            Root = root.AsReadOnly();
        }

        public IReadOnlyList<PermissionCatalogEntryDto> Ordinary { get; }
        public IReadOnlyList<PermissionCatalogEntryDto> Root { get; }
    }
}
