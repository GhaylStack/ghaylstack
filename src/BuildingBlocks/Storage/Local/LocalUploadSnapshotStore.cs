using GhaylStack.Framework.Storage.Services;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Storage.Local;

/// <summary>Storage-only mutation of protected upload objects. Never performs quota operations.</summary>
internal sealed class LocalUploadSnapshotStore(LocalStorageService storage, IOptions<LocalRetirementOptions>? retirement = null)
    : IUploadSnapshotStore, IUploadRetirementStore, IHistoricalRetirementStore
{
    public Task<bool> TryCreateAsync(string destinationKey, Stream content, long sizeBytes, string contentType,
        CancellationToken cancellationToken) =>
        CreateAsync(destinationKey, content, sizeBytes, contentType, false, cancellationToken);

    async Task<bool> IHistoricalRetirementStore.TrySaveProofAsync(string key, ReadOnlyMemory<byte> proof,
        CancellationToken cancellationToken)
    {
        if (retirement?.Value.ExclusiveManagedWriters != true)
        {
            throw new InvalidOperationException("A historical move proof requires exclusive managed writers.");
        }

        using var stream = HistoricalObject.OpenProof(proof);
        return await CreateAsync(key, stream, stream.Length, HistoricalObject.ProofMedia, true, cancellationToken)
            .ConfigureAwait(false);
    }

    private Task<bool> CreateAsync(string destinationKey, Stream content, long sizeBytes, string contentType,
        bool proof, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(content);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizeBytes);
        var tenant = storage.ActiveTenant();
        if (proof ? !ManagedUploadKeys.IsMoveProof(destinationKey, tenant) :
            !ManagedUploadKeys.IsSnapshot(destinationKey, tenant) && !ManagedUploadKeys.IsFinal(destinationKey, tenant))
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

    public Task RemoveStagingAsync(string stagingKey, CancellationToken cancellationToken) =>
        DiscardAsync(stagingKey, false, cancellationToken);

    Task IHistoricalRetirementStore.DiscardProofAsync(string key, CancellationToken cancellationToken) =>
        DiscardAsync(key, true, cancellationToken);

    private async Task DiscardAsync(string stagingKey, bool proof, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = storage.ActiveTenant();
        if (proof ? !ManagedUploadKeys.IsMoveProof(stagingKey, tenant) : !ManagedUploadKeys.IsStaging(stagingKey, tenant))
        {
            throw new UnauthorizedAccessException("The object is outside this tenant's staging area.");
        }

        var target = storage.Paths.Resolve(stagingKey, tenant) ??
            throw new UnauthorizedAccessException("Invalid staging destination.");
        using var fence = proof ? await LockAsync(target, cancellationToken).ConfigureAwait(false) :
            await LocalObjectFence.EnterAsync(storage.Paths, target, cancellationToken).ConfigureAwait(false);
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

    Task<string?> IHistoricalRetirementStore.GenerationAsync(string key, long sizeBytes,
        CancellationToken cancellationToken) => InspectGenerationAsync(key, sizeBytes, false, cancellationToken);

    Task<string?> IHistoricalRetirementStore.SuccessorGenerationAsync(string key, long sizeBytes,
        CancellationToken cancellationToken) => InspectGenerationAsync(key, sizeBytes, true, cancellationToken);

    private async Task<string?> InspectGenerationAsync(string key, long sizeBytes, bool successor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizeBytes);
        var tenant = storage.ActiveTenant();
        HistoricalObject.RequireKey(key, tenant, successor);
        var target = storage.Paths.Resolve(key, tenant) ??
            throw new UnauthorizedAccessException("Invalid historical object path.");
        if (retirement?.Value.ExclusiveManagedWriters != true)
        {
            return null;
        }

        using var fence = await LockAsync(target, cancellationToken).ConfigureAwait(false);
        if (storage.ActiveTenant() != tenant || !storage.Paths.HasRegularFile(target))
        {
            return null;
        }

        return Generation(target, sizeBytes);
    }

    private static string? Generation(LocalObject target, long sizeBytes)
    {
        var file = new FileInfo(target.Path);
        return file.Length == sizeBytes ? HistoricalObject.Generation(target.Path, sizeBytes,
            file.LastWriteTimeUtc.Ticks, null, null, file.CreationTimeUtc.Ticks) : null;
    }

    private async Task<FileStream> LockAsync(LocalObject target, CancellationToken token)
    {
        var volume = OperatingSystem.IsWindows() ? Path.GetPathRoot(target.Path)! : Path.GetDirectoryName(target.Path)!;
        if (retirement?.Value.ExclusiveManagedWriters != true || new DriveInfo(volume).DriveType != DriveType.Fixed)
        {
            throw new InvalidOperationException("Retirement requires exclusive managed writers on a trusted local volume.");
        }

        var fence = await LocalObjectFence.EnterAsync(storage.Paths, target, token).ConfigureAwait(false) ??
            throw new InvalidOperationException("Protected storage fencing is unavailable.");
        try
        {
            LocalObjectFence.RequireExclusive(fence);
            return fence;
        }
        catch
        {
            await fence.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public Task<bool> TryRetireAsync(string key, long sizeBytes, ReadOnlyMemory<byte> sha256,
        CancellationToken cancellationToken) => RetireAsync(key, null, sizeBytes, sha256, cancellationToken);

    Task<bool> IHistoricalRetirementStore.TryRetireHistoricalAsync(string key, string generation, long sizeBytes,
        ReadOnlyMemory<byte> sha256, CancellationToken cancellationToken)
    {
        HistoricalObject.RequireGeneration(generation);
        return RetireAsync(key, generation, sizeBytes, sha256, cancellationToken);
    }

    private async Task<bool> RetireAsync(string key, string? generation, long sizeBytes,
        ReadOnlyMemory<byte> sha256, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = storage.ActiveTenant();
        if (generation is not null)
        {
            HistoricalObject.RequireKey(key, tenant);
        }

        var expected = RetirementContent.Validate(generation is null ? key : "public/" + key, tenant, sizeBytes, sha256);
        var paths = storage.Paths;
        var target = paths.Resolve(key, tenant) ??
            throw new UnauthorizedAccessException("Invalid protected retirement path.");
        if (!paths.HasRegularFile(target))
        {
            return true;
        }

        using var fence = await LockAsync(target, cancellationToken).ConfigureAwait(false);
        if (!paths.HasRegularFile(target))
        {
            return true;
        }

        var stamp = Generation(target, sizeBytes);
        if (stamp is null || generation is not null && generation != stamp)
        {
            return false;
        }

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

        if (Generation(target, sizeBytes) != stamp)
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
