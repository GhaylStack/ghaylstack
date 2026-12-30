namespace GhaylStack.Modules.Files.Contracts;

/// <summary>Owner-specific authorization within the calling tenant.</summary>
public interface IFileAccessPolicy
{
    string OwnerType { get; }

    /// <summary>When true, even a successful mutation decision cannot authorize publication.</summary>
    bool RequiresPrivateFiles => false;

    Task<bool> CanAttachAsync(Guid? ownerId, string currentUserId, CancellationToken cancellationToken);

    Task<bool> CanReadAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken);

    Task<bool> CanDeleteAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken);

    Task<bool> CanChangeVisibilityAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken)
        => CanDeleteAsync(context, currentUserId, cancellationToken);
}

public sealed record FileAccessContext(
    Guid FileAssetId,
    string OwnerType,
    Guid? OwnerId,
    string CreatedByUserId,
    int Visibility);
