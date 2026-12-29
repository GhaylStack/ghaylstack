using GhaylStack.Framework.Shared.Constants;

namespace GhaylStack.Modules.Webhooks.Contracts.Authorization;

public static class WebhooksPermissions
{
    public static IReadOnlyList<GhaylPermission> All { get; } =
    [
        new("View Webhooks", nameof(Subscriptions.View), Subscriptions.Resource, IsBasic: true),
        new("Create Webhooks", nameof(Subscriptions.Create), Subscriptions.Resource),
        new("Delete Webhooks", nameof(Subscriptions.Delete), Subscriptions.Resource),
        new("Test Webhooks", nameof(Subscriptions.Test), Subscriptions.Resource)
    ];

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1034", Justification = "The public permission names are a versioned consumer contract.")]
    public static class Subscriptions
    {
        public const string Resource = "Webhooks";
        public const string View = "Permissions.Webhooks.View";
        public const string Create = "Permissions.Webhooks.Create";
        public const string Delete = "Permissions.Webhooks.Delete";
        public const string Test = "Permissions.Webhooks.Test";
    }
}
