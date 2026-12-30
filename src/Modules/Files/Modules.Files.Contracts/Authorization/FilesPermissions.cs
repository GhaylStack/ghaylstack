using GhaylStack.Framework.Shared.Constants;

namespace GhaylStack.Modules.Files.Contracts.Authorization;

public static class FilesPermissions
{
    public const string Resource = "Files";
    private const string Prefix = "Permissions." + Resource + ".";

    public const string Upload = Prefix + nameof(Upload);
    public const string DeleteOwn = Prefix + nameof(DeleteOwn);
    public const string DeleteAny = Prefix + nameof(DeleteAny);
    public const string ViewTrash = Prefix + nameof(ViewTrash);
    public const string Restore = Prefix + nameof(Restore);

    public static IReadOnlyList<GhaylPermission> All { get; } =
    [
        new("Upload files", nameof(Upload), Resource, IsBasic: true),
        new("Delete your own files", nameof(DeleteOwn), Resource, IsBasic: true),
        new("Delete any file", nameof(DeleteAny), Resource),
        new("View deleted files", nameof(ViewTrash), Resource),
        new("Restore deleted files", nameof(Restore), Resource),
    ];
}
