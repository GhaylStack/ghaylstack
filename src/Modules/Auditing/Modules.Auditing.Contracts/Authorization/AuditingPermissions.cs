using GhaylStack.Framework.Shared.Constants;

namespace GhaylStack.Modules.Auditing.Contracts.Authorization;

public static class AuditingPermissions
{
    public static class AuditTrails
    {
        public const string Resource = ResourceConstants.AuditTrails;
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
        public const string ViewCrossTenant = Prefix + nameof(ViewCrossTenant);
    }

    public static IReadOnlyList<GhaylPermission> All { get; } =
    [
        new("View audit trails", nameof(AuditTrails.View), AuditTrails.Resource, IsBasic: true),
        new("View audit trails across tenants", nameof(AuditTrails.ViewCrossTenant), AuditTrails.Resource, IsRoot: true),
    ];
}
