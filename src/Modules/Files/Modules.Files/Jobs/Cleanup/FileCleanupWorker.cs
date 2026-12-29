using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Services.Uploads;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Files.Jobs.Cleanup;

/// <summary>A selected row is only a hint. All destructive decisions use a fresh locked revision.</summary>
internal sealed partial class FileCleanupWorker(FilesDbContext db, string tenant,
    IMultiTenantContextAccessor<AppTenantInfo> accessor, IStorageService storage,
    IUploadSnapshotStore? snapshots, IUploadCleanupEvidence? evidence, DateTimeOffset now, DateTimeOffset deleteBefore)
{
    internal DateTimeOffset DeleteBefore { get; } = deleteBefore;

    internal void RequireTenant()
    {
        if (string.IsNullOrWhiteSpace(tenant) || db.TenantInfo?.Id != tenant ||
            accessor.MultiTenantContext.TenantInfo?.Id != tenant)
        {
            throw new InvalidOperationException("File cleanup requires a matching tenant context.");
        }
    }

    internal async Task<CleanupResult> ProcessAsync(FileAsset selected, bool deleted, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        RequireTenant();
        if (!Eligible(selected, deleted))
        {
            return CleanupResult.Skipped;
        }

        if (!FileCleanupKeys.IsCurrent(selected, tenant))
        {
            return CleanupResult.Deferred;
        }

        // Read-only preflight avoids taking a lock on every historical finalized row.
        if (!deleted && selected.Status != FileAssetStatus.PendingUpload &&
            !await storage.ExistsAsync(ReceiptPath(selected).Receipt, token).ConfigureAwait(false))
        {
            return CleanupResult.Skipped;
        }

        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            RequireTenant();
            if (db.Database.CurrentTransaction is not null)
            {
                throw new InvalidOperationException("File cleanup needs its own transaction.");
            }

            var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using var lifetime = transaction.ConfigureAwait(false);
            var row = await LockedAsync(selected.Id, ct).ConfigureAwait(false);
            if (row is null || !SameRevision(selected, row) || !Eligible(row, deleted))
            {
                return CleanupResult.Skipped;
            }

            if (!FileCleanupKeys.IsCurrent(row, tenant) ||
                await ReferencedAsync(row.StorageKey, row.Id, ct).ConfigureAwait(false))
            {
                return CleanupResult.Deferred;
            }

            var result = row.Status == FileAssetStatus.PendingUpload
                ? await RetirePendingAsync(row, ct).ConfigureAwait(false)
                : await RetirePublishedAsync(row, deleted, ct).ConfigureAwait(false);
            RequireTenant();
            if (result == CleanupResult.Removed)
            {
                var count = await AllRows().Where(file =>
                    file.Id == row.Id && file.StorageKey == row.StorageKey && file.Status == row.Status &&
                    file.IsDeleted == row.IsDeleted && file.DeletedOnUtc == row.DeletedOnUtc &&
                    file.UpdatedAtUtc == row.UpdatedAtUtc && file.UploadDeadline == row.UploadDeadline)
                    .ExecuteDeleteAsync(ct).ConfigureAwait(false);
                if (count != 1)
                {
                    throw new DbUpdateConcurrencyException("The locked file changed during cleanup.");
                }
            }

            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return result;
        }, token).ConfigureAwait(false);
    }

    private bool Eligible(FileAsset row, bool deleted)
    {
        if ((deleted || row.IsDeleted) && (!row.IsDeleted || row.DeletedOnUtc is not { } stamp || stamp >= DeleteBefore))
        {
            // Recovering staged leftovers must never shorten the restore window.
            return false;
        }

        return row.Status switch
        {
            FileAssetStatus.PendingUpload => row.UploadDeadline is { } deadline && deadline < now,
            FileAssetStatus.Available or FileAssetStatus.Quarantined => row.UploadDeadline is null,
            _ => false
        };
    }

    private static bool SameRevision(FileAsset left, FileAsset right) =>
        left.Id == right.Id && left.StorageKey == right.StorageKey && left.Status == right.Status &&
        left.IsDeleted == right.IsDeleted && left.DeletedOnUtc == right.DeletedOnUtc &&
        left.DeletedBy == right.DeletedBy && left.CreatedAtUtc == right.CreatedAtUtc &&
        left.UpdatedAtUtc == right.UpdatedAtUtc && left.UploadDeadline == right.UploadDeadline &&
        left.OwnerType == right.OwnerType && left.OwnerId == right.OwnerId &&
        left.CreatedByUserId == right.CreatedByUserId && left.Visibility == right.Visibility &&
        left.FileName == right.FileName && left.OriginalFileName == right.OriginalFileName &&
        left.SizeBytes == right.SizeBytes && left.ContentType == right.ContentType &&
        left.ScanStatus == right.ScanStatus;

    private IQueryable<FileAsset> AllRows() => db.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete])
        .Where(row => EF.Property<string>(row, "TenantId") == tenant);

    private Task<FileAsset?> LockedAsync(Guid id, CancellationToken token) =>
        UploadLock.Rows(db, tenant, id, includeDeleted: true).AsNoTracking()
            .SingleOrDefaultAsync(file => EF.Property<string>(file, "TenantId") == tenant && file.Id == id, token);

    private Task<bool> ReferencedAsync(string key, Guid? excluding, CancellationToken token)
    {
        var rows = AllRows();
        if (excluding is { } current)
        {
            rows = rows.Where(row => row.Id != current);
        }

        return rows.AnyAsync(row => row.StorageKey == key, token);
    }

    private UploadPath ReceiptPath(FileAsset row) => new(tenant, row.Id, row.StorageKey, string.Empty, 0, false);

    private async Task<CleanupResult> RetirePendingAsync(FileAsset row, CancellationToken token)
    {
        // A historical grant can address an eventual visible object. Only a separately audited
        // migration can establish ownership and retirement for a legacy uncharged key.
        if (!FileCleanupKeys.TryPending(row.StorageKey, tenant, row.Id, row.OwnerType, out var suffix) ||
            snapshots is null || row.UploadDeadline is not { } deadline ||
            !await SettledAsync(row, row.StorageKey, deadline, token).ConfigureAwait(false))
        {
            return CleanupResult.Deferred;
        }

        // A lost publication acknowledgment may have created either destination before a
        // matching receipt or relational commit. Retain every possible recovery reference.
        if (await storage.ExistsAsync(ReceiptPath(row).Receipt, token).ConfigureAwait(false) ||
            await storage.ExistsAsync("public/" + suffix, token).ConfigureAwait(false) ||
            await storage.ExistsAsync("private/" + suffix, token).ConfigureAwait(false))
        {
            return CleanupResult.Deferred;
        }

        await VerifyCurrentAsync(row, token).ConfigureAwait(false);
        await RemoveStagingAsync(row.StorageKey, row.Id, token).ConfigureAwait(false);
        return CleanupResult.Removed;
    }

    private async Task<CleanupResult> RetirePublishedAsync(FileAsset row, bool deleted, CancellationToken token)
    {
        var recovery = await RecoverReceiptAsync(row, deleted, token).ConfigureAwait(false);
        if (!deleted || recovery == CleanupResult.Deferred)
        {
            return recovery;
        }

        var metadata = await storage.HeadObjectAsync(row.StorageKey, token).ConfigureAwait(false);
        if (metadata is null || row.SizeBytes <= 0 || metadata.SizeBytes != row.SizeBytes ||
            !row.ContentType.Equals(metadata.ContentType, StringComparison.OrdinalIgnoreCase))
        {
            // Prior removal with a lost ledger acknowledgment cannot be credited again.
            return CleanupResult.Deferred;
        }

        await VerifyCurrentAsync(row, token).ConfigureAwait(false);
        // The scoped ordinary provider owns the sole refund when metering is enabled.
        await storage.RemoveAsync(row.StorageKey, token).ConfigureAwait(false);
        await ConfirmAbsentAsync(row.StorageKey, token).ConfigureAwait(false);
        return CleanupResult.Removed;
    }

    private async Task VerifyCurrentAsync(FileAsset row, CancellationToken token)
    {
        RequireTenant();
        if (await LockedAsync(row.Id, token).ConfigureAwait(false) is not { } current ||
            !SameRevision(row, current) || await ReferencedAsync(row.StorageKey, row.Id, token).ConfigureAwait(false))
        {
            throw new DbUpdateConcurrencyException("The cleanup decision is no longer current.");
        }
    }

    private async Task<bool> SettledAsync(FileAsset row, string key, DateTimeOffset deadline, CancellationToken token)
    {
        RequireTenant();
        var settled = evidence is not null && deadline < now && await evidence.IsSettledAsync(
            new PendingUploadRevision(tenant, row.Id, key, row.OwnerType, row.OwnerId, row.CreatedByUserId,
                row.CreatedAtUtc, row.UpdatedAtUtc, deadline, row.SizeBytes, row.ContentType, row.DeletedOnUtc),
            token).ConfigureAwait(false);
        RequireTenant();
        return settled;
    }

    private async Task RemoveStagingAsync(string key, Guid? excluding, CancellationToken token)
    {
        RequireTenant();
        if (await ReferencedAsync(key, excluding, token).ConfigureAwait(false))
        {
            throw new DbUpdateConcurrencyException("The staging object acquired a reference.");
        }

        await (snapshots ?? throw new InvalidOperationException("Protected storage is unavailable."))
            .RemoveStagingAsync(key, token).ConfigureAwait(false);
        await ConfirmAbsentAsync(key, token).ConfigureAwait(false);
    }

    private async Task ConfirmAbsentAsync(string key, CancellationToken token)
    {
        RequireTenant();
        if (await storage.ExistsAsync(key, token).ConfigureAwait(false))
        {
            throw new IOException("File removal remains unconfirmed.");
        }

        var remaining = await storage.DownloadAsync(key, token).ConfigureAwait(false);
        if (remaining is not null)
        {
            await remaining.Stream.DisposeAsync().ConfigureAwait(false);
            throw new IOException("File removal could not be independently confirmed.");
        }
    }
}
