using GhaylStack.Framework.Shared.Constants;

namespace GhaylStack.Modules.Multitenancy.Contracts.Authorization;

public static class MultitenancyPermissions
{
    public static class Tenants
    {
        public const string Resource = ResourceConstants.Tenants;
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
        public const string Create = Prefix + ActionConstants.Create;
        public const string Update = Prefix + ActionConstants.Update;
        public const string UpgradeSubscription = Prefix + ActionConstants.UpgradeSubscription;
        public const string ViewTheme = Prefix + nameof(ViewTheme);
        public const string UpdateTheme = Prefix + nameof(UpdateTheme);
    }

    public static IReadOnlyList<GhaylPermission> All { get; } =
    [
        new("View the tenant directory", nameof(Tenants.View), Tenants.Resource, IsRoot: true),
        new("Create tenants", nameof(Tenants.Create), Tenants.Resource, IsRoot: true),
        new("Edit tenant records", nameof(Tenants.Update), Tenants.Resource, IsRoot: true),
        new("Upgrade tenant subscriptions", nameof(Tenants.UpgradeSubscription), Tenants.Resource, IsRoot: true),
        new("View the tenant theme", nameof(Tenants.ViewTheme), Tenants.Resource, IsBasic: true),
        new("Change the tenant theme", nameof(Tenants.UpdateTheme), Tenants.Resource),
    ];
}
