using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Files.Services.Uploads;

internal sealed class UploadRecovery(FilesDbContext db, IStorageService storage, IUploadSnapshotStore? snapshots,
    IQuotaService quotas, ILogger logger)
{
    private static readonly Action<ILogger, Guid, Exception?> NeedsReconciliation = LoggerMessage.Define<Guid>(
        LogLevel.Error, new EventId(1850, nameof(NeedsReconciliation)),
        "Upload operation {EventId} requires storage or quota reconciliation.");

    private static readonly Action<ILogger, Guid, Guid, Exception?> VerifySnapshot = LoggerMessage.Define<Guid, Guid>(
        LogLevel.Warning, new EventId(1851, nameof(VerifySnapshot)),
        "Verify protected snapshot operation {OperationId} for file {FileAssetId} before cleanup.");

    internal static void Uncertain(ILogger logger, Guid id) => NeedsReconciliation(logger, id, null);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031",
        Justification = "Secondary cleanup or accounting errors must not replace a committed result or the primary failure.")]
    internal async Task ResolveAsync(UploadOutcome work)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = budget.Token;
        try
        {
            if (work.CommitStarted && !work.Committed)
            {
                await UnderLockAsync(work, verifyCommit: true, token).ConfigureAwait(false);
            }

            if (work.Debited && work.RolledBack && work.Publication is not null)
            {
                // Only release our own acknowledged charge after a proven rollback.
                await quotas.RecordAsync(work.Tenant, QuotaResource.StorageBytes,
                    -work.Publication.Proof.SizeBytes, token).ConfigureAwait(false);
            }
            else if ((work.DebitStarted && !work.Debited) || (work.Debited && !work.Committed))
            {
                Uncertain(logger, work.EventId);
            }

            if ((work.Committed || work.RolledBack) && work.OwnedCandidate is not null)
            {
                await UnderLockAsync(work, verifyCommit: false, token).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            Uncertain(logger, work.EventId);
            if (OwnedSnapshot(work, out var operation))
            {
                VerifySnapshot(logger, operation, work.Id, null);
            }
        }
    }

    private Task UnderLockAsync(UploadOutcome work, bool verifyCommit, CancellationToken token) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            if (db.TenantInfo?.Id != work.Tenant || db.Database.CurrentTransaction is not null)
            {
                throw UploadBoundary.Unverified();
            }

            var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using var lifetime = transaction.ConfigureAwait(false);
            var row = await UploadLock.Rows(db, work.Tenant, work.Id, includeDeleted: true)
                .AsNoTracking().SingleOrDefaultAsync(ct).ConfigureAwait(false);
            if (verifyCommit)
            {
                Classify(work, row);
            }
            else
            {
                await RetireAsync(work, row, ct).ConfigureAwait(false);
            }

            await transaction.CommitAsync(ct).ConfigureAwait(false);
        }, token);

    private static void Classify(UploadOutcome work, FileAsset? row)
    {
        if (row is { Status: FileAssetStatus.PendingUpload, IsDeleted: false } &&
            row.StorageKey == work.Path?.Source && row.CreatedByUserId == work.Actor)
        {
            work.RolledBack = true;
            return;
        }

        if (row is not null && work.Publication is { } completed && work.Result is not null &&
            row.StorageKey == completed.Proof.Destination && row.Status == work.Result.Status &&
            row.SizeBytes == completed.Proof.SizeBytes && row.ScanStatus == completed.Proof.Verdict &&
            row.CreatedByUserId == work.Actor && row.UpdatedAtUtc is { } stamp &&
            stamp.Ticks / 10 == work.UpdatedAtUtc?.Ticks / 10)
        {
            work.Committed = true;
        }
    }

    private static bool OwnedSnapshot(UploadOutcome work, out Guid operation)
    {
        operation = Guid.Empty;
        return work.OwnedCandidate is { } key && work.Path is { } path && path.Id == work.Id &&
            path.Tenant == work.Tenant && key.Split('/') is { Length: 7 } parts &&
            Guid.TryParseExact(parts[5], "N", out operation) && operation != Guid.Empty && operation != work.Id &&
            key == path.Candidate(operation);
    }

    private async Task RetireAsync(UploadOutcome work, FileAsset? row, CancellationToken token)
    {
        var path = work.Path ?? throw UploadBoundary.Unverified();
        var candidate = work.OwnedCandidate ?? throw UploadBoundary.Unverified();
        if (row is null || row.CreatedByUserId != work.Actor || !OwnedSnapshot(work, out _) || snapshots is null)
        {
            throw UploadBoundary.Unverified();
        }

        // Remove only the server snapshot this attempt actually created. Keep the signed PUT
        // destination occupied until the worker has proved expiry, drain and absence of references.
        // The protected receipt remains available for that verification and for visibility changes.
        if (work.Committed)
        {
            if (work.Publication is not { } completed || row.StorageKey != completed.Proof.Destination ||
                row.SizeBytes != completed.Proof.SizeBytes || row.ScanStatus != completed.Proof.Verdict ||
                row.Status != work.Result?.Status)
            {
                throw UploadBoundary.Unverified();
            }
        }
        else
        {
            if (row.Status != FileAssetStatus.PendingUpload || row.StorageKey != path.Source)
            {
                throw UploadBoundary.Unverified();
            }

            if (path.Legacy)
            {
                // An older grant can replace its target. Preserve a potentially unique snapshot.
                var proof = work.Publication?.Proof ?? throw UploadBoundary.Unverified();
                var transfer = new UploadTransfer(storage, snapshots, proof.SizeBytes, proof.MediaType);
                await transfer.VerifyAsync(path.Source, proof.Digest, token).ConfigureAwait(false);
            }
        }

        await RemoveUnreferencedAsync(candidate, token).ConfigureAwait(false);
    }

    private async Task RemoveUnreferencedAsync(string key, CancellationToken token)
    {
        if (snapshots is null || await db.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete])
            .AnyAsync(file => file.StorageKey == key, token).ConfigureAwait(false))
        {
            throw UploadBoundary.Unverified();
        }

        await snapshots.RemoveStagingAsync(key, token).ConfigureAwait(false);
        if (await storage.ExistsAsync(key, token).ConfigureAwait(false))
        {
            throw UploadBoundary.Unverified();
        }
    }
}
