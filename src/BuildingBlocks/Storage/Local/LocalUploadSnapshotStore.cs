using GhaylStack.Framework.Storage.Services;

namespace GhaylStack.Framework.Storage.Local;

/// <summary>Storage-only mutation of protected upload objects. Never performs quota operations.</summary>
internal sealed class LocalUploadSnapshotStore(LocalStorageService storage) : IUploadSnapshotStore
{
    public Task<bool> TryCreateAsync(string destinationKey, Stream content, long sizeBytes, string contentType,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(content);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizeBytes);
        var tenant = storage.ActiveTenant();
        if (!(ManagedUploadKeys.IsSnapshot(destinationKey, tenant) || ManagedUploadKeys.IsFinal(destinationKey, tenant)))
        {
            throw new UnauthorizedAccessException("Unsupported protected upload destination.");
        }

        StoragePath.ValidateContentType(contentType);
        if (!ValidatedUpload.MimeType(destinationKey).Equals(contentType, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The media type does not match the upload.", nameof(contentType));
        }

        var target = storage.Paths.Resolve(destinationKey, tenant) ??
            throw new UnauthorizedAccessException("Invalid upload destination.");
        return LocalConditionalWrite.PublishAsync(storage.Paths, target, content, sizeBytes, sizeBytes,
            () => ValueTask.FromResult(storage.ActiveTenant() == tenant), cancellationToken);
    }

    public Task RemoveStagingAsync(string stagingKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = storage.ActiveTenant();
        if (!ManagedUploadKeys.IsStaging(stagingKey, tenant))
        {
            throw new UnauthorizedAccessException("The object is outside this tenant's staging area.");
        }

        var target = storage.Paths.Resolve(stagingKey, tenant) ??
            throw new UnauthorizedAccessException("Invalid staging destination.");
        if (storage.Paths.HasRegularFile(target))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (storage.ActiveTenant() != tenant)
            {
                throw new UnauthorizedAccessException("The selected tenant has changed.");
            }

            File.Delete(target.Path);
        }

        if (storage.Paths.HasRegularFile(target))
        {
            throw new IOException("Staging retirement did not complete.");
        }

        return Task.CompletedTask;
    }
}
