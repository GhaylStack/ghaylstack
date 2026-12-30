using GhaylStack.Framework.Shared.Constants;

namespace GhaylStack.Modules.Notifications.Contracts.Authorization;

public static class NotificationPermissions
{
    public static class Inbox
    {
        public const string Resource = "Notifications.Inbox";
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
        public const string MarkRead = Prefix + nameof(MarkRead);
    }

    public static IReadOnlyList<GhaylPermission> All { get; } =
    [
        new("View your notifications", nameof(Inbox.View), Inbox.Resource, IsBasic: true),
        new("Mark your notifications as read", nameof(Inbox.MarkRead), Inbox.Resource, IsBasic: true),
    ];
}
