using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Services.Uploads;

namespace GhaylStack.Modules.Files.Jobs.Cleanup;

internal sealed partial class FileCleanupWorker
{
    private async Task<CleanupResult> RecoverReceiptAsync(FileAsset row, bool deleting, CancellationToken token)
    {
        RequireTenant();
        var receipt = ReceiptPath(row);
        if (!await storage.ExistsAsync(receipt.Receipt, token).ConfigureAwait(false))
        {
            return CleanupResult.Skipped;
        }

        var proof = await UploadReceipt.ReadAsync(receipt, storage, token).ConfigureAwait(false);
        if (proof is null || snapshots is null || !MatchesPublication(row, proof, out var sourceSuffix) ||
            proof.UploadDeadline is not { } deadline)
        {
            return CleanupResult.Deferred;
        }

        var path = new UploadPath(tenant, row.Id, proof.Source, sourceSuffix, 0, false);
        var candidate = path.Candidate(proof.Operation);
        var hasSource = await storage.ExistsAsync(path.Source, token).ConfigureAwait(false);
        var hasCandidate = await storage.ExistsAsync(candidate, token).ConfigureAwait(false);
        if (!deleting && !hasSource && !hasCandidate)
        {
            return CleanupResult.Skipped;
        }

        if (!await SettledAsync(row, path.Source, deadline, token).ConfigureAwait(false) ||
            await ReferencedAsync(path.Source, null, token).ConfigureAwait(false) ||
            await ReferencedAsync(candidate, null, token).ConfigureAwait(false))
        {
            return CleanupResult.Deferred;
        }

        // The server-only receipt binds the attempt. Digest equality is an additional
        // integrity check and never grants authority over an unrelated object.
        var transfer = new UploadTransfer(storage, snapshots, proof.SizeBytes, proof.MediaType);
        await transfer.VerifyAsync(row.StorageKey, proof.Digest, token).ConfigureAwait(false);
        if (hasCandidate)
        {
            await transfer.VerifyAsync(candidate, proof.Digest, token).ConfigureAwait(false);
        }

        if (hasSource)
        {
            await transfer.VerifyAsync(path.Source, proof.Digest, token).ConfigureAwait(false);
        }

        await VerifyCurrentAsync(row, token).ConfigureAwait(false);
        if (hasCandidate)
        {
            await RemoveStagingAsync(candidate, null, token).ConfigureAwait(false);
        }

        if (hasSource)
        {
            await RemoveStagingAsync(path.Source, null, token).ConfigureAwait(false);
        }

        // Keep the original receipt. Neither a matching row nor absence of these two
        // objects proves that all previous attempts and external charges are settled.
        return hasCandidate || hasSource ? CleanupResult.Recovered : CleanupResult.Skipped;
    }

    private bool MatchesPublication(FileAsset row, UploadReceipt proof, out string sourceSuffix)
    {
        sourceSuffix = string.Empty;
        if (proof.TenantId != tenant || proof.AssetId != row.Id || proof.Operation == Guid.Empty ||
            proof.Operation == row.Id || proof.Verdict != row.ScanStatus || proof.SizeBytes != row.SizeBytes ||
            proof.SizeBytes <= 0 || proof.MediaType != row.ContentType || !Digest(proof.Lifecycle) ||
            !Digest(proof.Digest) || !FileCleanupKeys.TryPending(proof.Source, tenant, row.Id, row.OwnerType, out sourceSuffix))
        {
            return false;
        }

        var visible = "public/" + sourceSuffix;
        var hidden = "private/" + sourceSuffix;
        return row.Status switch
        {
            FileAssetStatus.Quarantined => proof.Verdict == ScanStatus.Infected &&
                proof.Destination == hidden && row.StorageKey == hidden,
            FileAssetStatus.Available => proof.Verdict == ScanStatus.Clean &&
                (proof.Destination == visible || proof.Destination == hidden) &&
                (row.StorageKey == visible || row.StorageKey == hidden) &&
                FileCleanupKeys.UnderRoot(row.StorageKey, row.Visibility),
            _ => false
        };
    }

    private static bool Digest(string? value) => value is { Length: 64 } &&
        value.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');
}
