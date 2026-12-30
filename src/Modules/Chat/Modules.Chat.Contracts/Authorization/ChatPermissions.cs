using GhaylStack.Framework.Shared.Constants;

namespace GhaylStack.Modules.Chat.Contracts.Authorization;

public static class ChatPermissions
{
    public static class Channels
    {
        public const string Resource = "Chat.Channels";
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
        public const string Create = Prefix + ActionConstants.Create;
        public const string ManageAll = Prefix + nameof(ManageAll);
    }

    public static class Messages
    {
        public const string Resource = "Chat.Messages";
        private const string Prefix = "Permissions." + Resource + ".";

        public const string Send = Prefix + nameof(Send);
        public const string EditOwn = Prefix + nameof(EditOwn);
        public const string DeleteOwn = Prefix + nameof(DeleteOwn);
        public const string DeleteAny = Prefix + nameof(DeleteAny);
    }

    public static IReadOnlyList<GhaylPermission> All { get; } =
    [
        new("View chat channels", nameof(Channels.View), Channels.Resource, IsBasic: true),
        new("Create chat channels", nameof(Channels.Create), Channels.Resource, IsBasic: true),
        new("Manage all chat channels", nameof(Channels.ManageAll), Channels.Resource),

        new("Send messages", nameof(Messages.Send), Messages.Resource, IsBasic: true),
        new("Edit your own messages", nameof(Messages.EditOwn), Messages.Resource, IsBasic: true),
        new("Delete your own messages", nameof(Messages.DeleteOwn), Messages.Resource, IsBasic: true),
        new("Delete any message", nameof(Messages.DeleteAny), Messages.Resource),
    ];
}
