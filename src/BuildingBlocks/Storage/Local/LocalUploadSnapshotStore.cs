using GhaylStack.Framework.Storage.Services;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Storage.Local;

/// <summary>Storage-only mutation of protected upload objects. Never performs quota operations.</summary>
internal sealed class LocalUploadSnapshotStore(LocalStorageService storage, IOptions<LocalRetirementOptions>? retirement = null)
    : IUploadSnapshotStore, IUploadRetirementStore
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

    public async Task RemoveStagingAsync(string stagingKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = storage.ActiveTenant();
        if (!ManagedUploadKeys.IsStaging(stagingKey, tenant))
        {
            throw new UnauthorizedAccessException("The object is outside this tenant's staging area.");
        }

        var target = storage.Paths.Resolve(stagingKey, tenant) ??
            throw new UnauthorizedAccessException("Invalid staging destination.");
        using var fence = await LocalObjectFence.EnterAsync(storage.Paths, target, cancellationToken).ConfigureAwait(false);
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
    }

    public async Task<bool> TryRetireAsync(string key, long sizeBytes, ReadOnlyMemory<byte> sha256,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = storage.ActiveTenant();
        var expected = RetirementContent.Validate(key, tenant, sizeBytes, sha256);
        var paths = storage.Paths;
        var target = paths.Resolve(key, tenant) ??
            throw new UnauthorizedAccessException("Invalid protected retirement path.");
        if (!paths.HasRegularFile(target))
        {
            return true;
        }

        var volume = OperatingSystem.IsWindows() ? Path.GetPathRoot(target.Path)! : Path.GetDirectoryName(target.Path)!;
        if (retirement?.Value.ExclusiveManagedWriters != true || new DriveInfo(volume).DriveType != DriveType.Fixed)
        {
            throw new InvalidOperationException("Retirement requires exclusive managed writers on a trusted local volume.");
        }

        using var fence = await LocalObjectFence.EnterAsync(paths, target, cancellationToken).ConfigureAwait(false) ??
            throw new InvalidOperationException("Protected storage fencing is unavailable.");
        LocalObjectFence.RequireExclusive(fence);
        if (!paths.HasRegularFile(target))
        {
            return true;
        }

        var stamp = File.GetLastWriteTimeUtc(target.Path);
        using (var input = new FileStream(target.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            if (input.Length != sizeBytes ||
                !await RetirementContent.MatchesAsync(input, sizeBytes, expected, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (storage.ActiveTenant() != tenant)
        {
            throw new UnauthorizedAccessException("The selected tenant has changed.");
        }

        if (!paths.HasRegularFile(target))
        {
            return true;
        }

        if (new FileInfo(target.Path).Length != sizeBytes || File.GetLastWriteTimeUtc(target.Path) != stamp)
        {
            return false;
        }

        File.Delete(target.Path);
        if (paths.HasRegularFile(target))
        {
            throw new IOException("Protected retirement could not be verified.");
        }

        return true;
    }
}
