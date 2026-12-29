using System.Diagnostics;
using System.Net;
using System.Runtime.ExceptionServices;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Localization;
using GhaylStack.Modules.Files.Services;
using GhaylStack.Modules.Files.Services.Uploads;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Files.Features.v1.FinalizeUpload;

public sealed partial class FinalizeUploadCommandHandler(
    FilesDbContext db,
    IStorageService storage,
    IFileScanner scanner,
    IQuotaService quotas,
    IOutboxWriter outbox,
    ICurrentUser currentUser,
    FileStorageRelocator relocator,
    ILogger<FinalizeUploadCommandHandler> logger,
    FileAccessPolicyRegistry? policies = null,
    IUploadSnapshotStore? snapshots = null,
    IOptions<FilesOptions>? options = null,
    IHostEnvironment? environment = null) : ICommandHandler<FinalizeUploadCommand, FileAssetDto>
{
    public async ValueTask<FileAssetDto> Handle(FinalizeUploadCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = UploadBoundary.Tenant(db, currentUser);
        var actor = UploadBoundary.Actor(currentUser);
        var work = new UploadOutcome(cmd.FileAssetId, tenant, actor);

        // The compatibility dependency remains available to existing callers. A mutable pending
        // object cannot be finalized via the metered relocation path.
        ArgumentNullException.ThrowIfNull(relocator);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(token => TryOnceAsync(work, token), cancellationToken)
            .ConfigureAwait(false);
        var recovery = new UploadRecovery(db, storage, snapshots, quotas, logger);
        await recovery.ResolveAsync(work).ConfigureAwait(false);
        if (work.Rejection is not null && work.Committed)
        {
            throw work.Rejection;
        }

        if (!work.Committed || work.Failure?.SourceException is OperationCanceledException)
        {
            work.Failure?.Throw();
            throw UploadBoundary.Unverified();
        }

        cancellationToken.ThrowIfCancellationRequested();
        return work.Result ?? throw UploadBoundary.Unverified();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031",
        Justification = "Preserve the original failure across transaction disposal and external quota recovery.")]
    private async Task TryOnceAsync(UploadOutcome work, CancellationToken token)
    {
        var transaction = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
        FileAsset? asset = null;
        try
        {
            asset = await UploadLock.CurrentAsync(db, work.Tenant, work.Id, token).ConfigureAwait(false)
                ?? throw UploadBoundary.Missing();
            await PrepareAsync(work, asset, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            work.CommitStarted = true;
            await transaction.CommitAsync(token).ConfigureAwait(false);
            work.Committed = true;
        }
        catch (Exception error)
        {
            // An execution strategy may retry opening a transaction. Never blindly replay a
            // provider mutation or an external debit after the transaction was opened.
            work.Failure = ExceptionDispatchInfo.Capture(error);
            if (!work.CommitStarted)
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    work.RolledBack = true;
                }
                catch (Exception)
                {
                    UploadRecovery.Uncertain(logger, work.EventId);
                }
            }
        }
        finally
        {
            if (asset is not null)
            {
                db.Entry(asset).State = EntityState.Detached;
            }

            try
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                UploadRecovery.Uncertain(logger, work.EventId);
            }
        }
    }

    private async Task PrepareAsync(UploadOutcome work, FileAsset asset, CancellationToken token)
    {
        if (!asset.CreatedByUserId.Equals(work.Actor, StringComparison.Ordinal))
        {
            throw new ForbiddenException("not your pending file")
                .Localized<FilesResources>("Files.NotYourPendingFile");
        }

        var policy = policies?.Resolve(asset.OwnerType);
        if (policy is null || !UploadBoundary.Supports(policy, asset.OwnerType, asset.Visibility) ||
            !await policy.CanAttachAsync(asset.OwnerId, work.Actor, token).ConfigureAwait(false))
        {
            throw UploadBoundary.Denied();
        }

        if (asset.Status != FileAssetStatus.PendingUpload)
        {
            throw new CustomException("file already finalized", errors: null, HttpStatusCode.Conflict)
                .Localized<FilesResources>("Files.AlreadyFinalized");
        }

        if (snapshots is null || options is null)
        {
            throw UploadBoundary.Unverified();
        }

        var path = UploadPath.Parse(asset, work.Tenant, options.Value);
        work.Path = path;
        var metadata = await storage.HeadObjectAsync(path.Source, token).ConfigureAwait(false)
            ?? throw UploadBoundary.NoObject();
        work.Rejection = UploadPublication.Rejection(path, asset, metadata);
        if (work.Rejection is not null)
        {
            await PreserveRejectedAsync(work, asset, token).ConfigureAwait(false);
            return;
        }

        var publication = await UploadPublication.InspectAsync(path, asset, metadata.SizeBytes, storage, snapshots,
            scanner, environment, work, token).ConfigureAwait(false);
        work.Publication = publication;
        if (UploadBoundary.Tenant(db, currentUser) != work.Tenant || UploadBoundary.Actor(currentUser) != work.Actor ||
            !await policy.CanAttachAsync(asset.OwnerId, work.Actor, token).ConfigureAwait(false))
        {
            throw UploadBoundary.Denied();
        }

        await publication.StageTransitionAsync(db, storage, snapshots, asset, token).ConfigureAwait(false);
        await db.SaveChangesAsync(token).ConfigureAwait(false);
        work.UpdatedAtUtc = asset.UpdatedAtUtc;
        var finalized = new FileFinalizedIntegrationEvent(work.EventId, DateTime.UtcNow, work.Tenant,
            Activity.Current?.Id ?? Guid.NewGuid().ToString("D"), "Files", asset.Id, asset.OwnerType, asset.OwnerId,
            asset.ContentType, asset.SizeBytes, (int)asset.Status);
        await outbox.AddAsync(finalized, token).ConfigureAwait(false);

        work.DebitStarted = true;
        await quotas.RecordAsync(work.Tenant, QuotaResource.StorageBytes, asset.SizeBytes, token).ConfigureAwait(false);
        work.Debited = true;
        await publication.PublishAsync(storage, snapshots, token).ConfigureAwait(false);
        work.Result = new FileAssetDto(asset.Id, asset.OwnerType, asset.OwnerId, asset.OriginalFileName,
            asset.ContentType, asset.SizeBytes, asset.Visibility, asset.Status, (int)asset.ScanStatus, asset.CreatedAtUtc,
            null, asset.CreatedByUserId, asset.DeletedOnUtc, asset.DeletedBy);
    }

    private async Task PreserveRejectedAsync(UploadOutcome work, FileAsset asset, CancellationToken token)
    {
        var deadline = asset.UploadDeadline;
        if (UploadBoundary.Tenant(db, currentUser) != work.Tenant || UploadBoundary.Actor(currentUser) != work.Actor)
        {
            throw UploadBoundary.Denied();
        }

        db.FileAssets.Remove(asset);
        await db.SaveChangesAsync(token).ConfigureAwait(false);

        // The worker needs the original pending identity to retire even a rejected PUT after drain.
        // Verify the interceptor persisted a tombstone inside this transaction before returning the 400.
        var retained = await UploadLock.Rows(db, work.Tenant, work.Id, includeDeleted: true).AsNoTracking()
            .SingleOrDefaultAsync(token).ConfigureAwait(false);
        if (retained is not { IsDeleted: true, DeletedOnUtc: not null, Status: FileAssetStatus.PendingUpload } ||
            retained.StorageKey != work.Path?.Source || retained.CreatedByUserId != work.Actor ||
            retained.UploadDeadline != deadline || UploadBoundary.Tenant(db, currentUser) != work.Tenant ||
            UploadBoundary.Actor(currentUser) != work.Actor)
        {
            throw UploadBoundary.Unverified();
        }
    }
}
