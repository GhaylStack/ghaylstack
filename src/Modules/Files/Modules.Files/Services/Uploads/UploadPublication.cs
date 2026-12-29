using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Services.Delivery;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Modules.Files.Services.Uploads;

internal sealed record UploadPublication(UploadPath Path, string Candidate, UploadReceipt Proof, bool Reuse)
{
    internal static CustomException? Rejection(UploadPath path, FileAsset file, StoredObjectMetadata metadata)
    {
        var size = metadata.SizeBytes;
        var declared = file.SizeBytes;
        var tolerance = Math.Max(1024L, declared / 100);
        // Compare the excess to avoid overflowing the upper bound.
        if (size > declared && size - declared > tolerance)
        {
            return UploadBoundary.Oversize(size, declared);
        }

        if (size > path.Maximum)
        {
            return UploadBoundary.Oversize(size, path.Maximum);
        }

        return file.ContentType.Equals(metadata.ContentType, StringComparison.OrdinalIgnoreCase)
            ? null : UploadBoundary.TypeMismatch();
    }

    internal static async Task<UploadPublication> InspectAsync(UploadPath path, FileAsset asset,
        long bytes, IStorageService storage, IUploadSnapshotStore snapshots, IFileScanner scanner,
        IHostEnvironment? environment, UploadOutcome work, CancellationToken token)
    {
        if (bytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bytes), "Actual size must be positive.");
        }

        if (!ManagedFileReader.AllowedType(asset.FileName, asset.ContentType) || scanner is null ||
            (scanner is NoOpFileScanner && environment?.IsDevelopment() != true &&
                environment?.IsEnvironment("Testing") != true))
        {
            throw UploadBoundary.Unverified();
        }

        var operation = Guid.NewGuid();
        var candidate = path.Candidate(operation);
        var transfer = new UploadTransfer(storage, snapshots, bytes, asset.ContentType);
        var digest = await transfer.CaptureAsync(path.Source, candidate, work, token).ConfigureAwait(false);
        var verdict = scanner is IContentBoundFileScanner verifier
            ? await verifier.ScanAsync(candidate, Convert.FromHexString(digest), token).ConfigureAwait(false)
            : await scanner.ScanAsync(candidate, token).ConfigureAwait(false);
        if (verdict is not (ScanStatus.Clean or ScanStatus.Infected))
        {
            throw UploadBoundary.Unverified();
        }

        await transfer.VerifyAsync(candidate, digest, token).ConfigureAwait(false);
        var previous = await UploadReceipt.ReadAsync(path, storage, token).ConfigureAwait(false);
        var proof = UploadReceipt.Create(path, previous?.Operation ?? operation, asset, bytes, digest, verdict);
        if (previous is not null && previous != proof)
        {
            throw UploadBoundary.Unverified();
        }

        return new UploadPublication(path, candidate, proof, previous is not null);
    }

    internal async Task StageTransitionAsync(FilesDbContext db, IStorageService storage, IUploadSnapshotStore snapshots,
        FileAsset asset, CancellationToken token)
    {
        // An active or restorable reference always wins, even if its bytes happen to match.
        if (await db.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete])
            .AnyAsync(file => file.StorageKey == Proof.Destination, token).ConfigureAwait(false))
        {
            throw UploadBoundary.Unverified();
        }

        if (Reuse)
        {
            var transfer = new UploadTransfer(storage, snapshots, Proof.SizeBytes, Proof.MediaType);
            await transfer.VerifyAsync(Proof.Destination, Proof.Digest, token).ConfigureAwait(false);
        }
        else if (await storage.ExistsAsync(Proof.Destination, token).ConfigureAwait(false))
        {
            throw UploadBoundary.Unverified();
        }

        var last = asset.UpdatedAtUtc ?? asset.CreatedAtUtc;
        if (Path.Legacy)
        {
            // Old PUTs can still address the former filename. Keep the original display name intact.
            db.Entry(asset).Property(file => file.FileName).CurrentValue = System.IO.Path.GetFileName(Proof.Destination);
        }

        asset.RelocateStorage(Proof.Destination);
        asset.MarkAvailable(Proof.SizeBytes, Proof.Verdict);
        if (!asset.UpdatedAtUtc.HasValue || asset.UpdatedAtUtc.Value.Ticks / 10 <= last.Ticks / 10)
        {
            var next = new DateTime(checked((last.Ticks / 10 + 1) * 10), DateTimeKind.Utc);
            db.Entry(asset).Property(file => file.UpdatedAtUtc).CurrentValue = next;
        }
    }

    internal async Task PublishAsync(IStorageService storage, IUploadSnapshotStore snapshots, CancellationToken token)
    {
        var transfer = new UploadTransfer(storage, snapshots, Proof.SizeBytes, Proof.MediaType);
        if (!Reuse)
        {
            await transfer.CreateAsync(Candidate, Proof.Destination, token).ConfigureAwait(false);
        }

        await transfer.VerifyAsync(Proof.Destination, Proof.Digest, token).ConfigureAwait(false);
        if (!Reuse)
        {
            await Proof.SaveAsync(Path, snapshots, storage, token).ConfigureAwait(false);
        }
    }
}
