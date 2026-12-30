using GhaylStack.Framework.Shared.Constants;

namespace GhaylStack.Modules.Tickets.Contracts.Authorization;

public static class TicketsPermissions
{
    public static class Tickets
    {
        public const string Resource = "Tickets";
        private const string Prefix = "Permissions." + Resource + ".";

        public const string ManageSla = Prefix + nameof(ManageSla);
        public const string Respond = Prefix + nameof(Respond);
        public const string View = Prefix + ActionConstants.View;
        public const string Create = Prefix + ActionConstants.Create;
        public const string Update = Prefix + ActionConstants.Update;
        public const string Delete = Prefix + ActionConstants.Delete;
        public const string Restore = Prefix + nameof(Restore);
        public const string Assign = Prefix + nameof(Assign);
        public const string Resolve = Prefix + nameof(Resolve);
        public const string Reopen = Prefix + nameof(Reopen);
        public const string Close = Prefix + nameof(Close);
        public const string Comment = Prefix + nameof(Comment);
    }

    public static IReadOnlyList<GhaylPermission> All { get; } =
    [
        new("Manage ticket service level agreements", nameof(Tickets.ManageSla), Tickets.Resource),
        new("Respond to tickets", nameof(Tickets.Respond), Tickets.Resource),
        new("View tickets", nameof(Tickets.View), Tickets.Resource, IsBasic: true),
        new("Create tickets", nameof(Tickets.Create), Tickets.Resource),
        new("Edit tickets", nameof(Tickets.Update), Tickets.Resource),
        new("Delete tickets", nameof(Tickets.Delete), Tickets.Resource),
        new("Restore deleted tickets", nameof(Tickets.Restore), Tickets.Resource),
        new("Assign tickets", nameof(Tickets.Assign), Tickets.Resource),
        new("Resolve tickets", nameof(Tickets.Resolve), Tickets.Resource),
        new("Reopen tickets", nameof(Tickets.Reopen), Tickets.Resource),
        new("Close tickets", nameof(Tickets.Close), Tickets.Resource),
        new("Comment on tickets", nameof(Tickets.Comment), Tickets.Resource),
    ];
}
