namespace GhaylStack.Modules.Identity.Authorization;

public sealed class PermissionSyncOptions
{
    public const string SectionName = nameof(PermissionSyncOptions);

    /// <summary>Set to false on hosts that register only a subset of the application catalog.</summary>
    public bool RemoveRevoked { get; set; } = true;
}
