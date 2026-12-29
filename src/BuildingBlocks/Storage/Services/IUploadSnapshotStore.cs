namespace GhaylStack.Framework.Storage.Services;

/// <summary>
/// Privileged tenant-bound storage for upload finalization. These operations never adjust quota.
/// Providers must reject foreign keys and must not issue a client write capability for a snapshot.
/// </summary>
public interface IUploadSnapshotStore
{
    /// <summary>
    /// Atomically publish an exact-size object only if absent. Return false only on a pre-existing
    /// destination. The caller owns the read-only, single-pass input and disposes it. A failure
    /// with an uncertain outcome never establishes ownership or permission to remove the object.
    /// </summary>
    Task<bool> TryCreateAsync(string destinationKey, Stream content, long sizeBytes, string contentType,
        CancellationToken cancellationToken);

    /// <summary>Remove only an unmetered tenant staging key. Verify absence or report failure.</summary>
    Task RemoveStagingAsync(string stagingKey, CancellationToken cancellationToken);
}
