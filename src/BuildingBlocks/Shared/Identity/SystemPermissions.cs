namespace GhaylStack.Framework.Shared.Constants;

public static class SystemPermissions
{
    public static class Hangfire
    {
        public const string Resource = ResourceConstants.Hangfire;
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
    }

    public static class Dashboard
    {
        public const string Resource = ResourceConstants.Dashboard;
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
    }

    /// <summary>Cross-tenant resource names. Every operation here requires explicit root authority.</summary>
    public static class Platform
    {
        public const string Tenants = "Platform.Tenants";
        public const string Plans = "Platform.Plans";
        public const string Subscriptions = "Platform.Subscriptions";
        public const string Invoices = "Platform.Invoices";
        public const string Webhooks = "Platform.Webhooks";
        public const string Audits = "Platform.Audits";
        public const string Users = "Platform.Users";
    }

    public static IReadOnlyList<GhaylPermission> All { get; } =
    [
        new("View background jobs", nameof(Hangfire.View), Hangfire.Resource, IsBasic: true),

        new("View the dashboard", nameof(Dashboard.View), Dashboard.Resource, IsBasic: true),

        new("List tenants across the platform", ActionConstants.View, Platform.Tenants, IsRoot: true),
        new("Create tenants on the platform", ActionConstants.Create, Platform.Tenants, IsRoot: true),
        new("Edit tenants on the platform", ActionConstants.Update, Platform.Tenants, IsRoot: true),
        new("Suspend tenants on the platform", "Suspend", Platform.Tenants, IsRoot: true),
        new("Delete tenants from the platform", ActionConstants.Delete, Platform.Tenants, IsRoot: true),
        new("Manage platform plans", "Manage", Platform.Plans, IsRoot: true),
        new("Manage subscriptions across tenants", "Manage", Platform.Subscriptions, IsRoot: true),
        new("Administer invoices across tenants", "Admin", Platform.Invoices, IsRoot: true),
        new("Admin Webhooks", "Admin", Platform.Webhooks, IsRoot: true),
        new("View platform audits for all tenants", "ViewAll", Platform.Audits, IsRoot: true),
        new("Impersonate users across tenants", "Impersonate", Platform.Users, IsRoot: true),
    ];
}
