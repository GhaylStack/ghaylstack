using System.Diagnostics;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Features.v1.Internal;
using GhaylStack.Modules.Files.Jobs.Cleanup;
using GhaylStack.Modules.Files.Services.Delivery;
using GhaylStack.Modules.Files.Services.Uploads;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Files.Services;

/// <summary>
/// Serialize the authorization decision, conditional publication and metadata transition against a tenant row.
/// The callback authorizes the operation. Retiring the prior bytes requires a separate proof under a fresh lock.
/// </summary>
public sealed partial class FileStorageRelocator
{
    private static readonly Action<ILogger, Guid, string, string, Exception?> Moved = LoggerMessage.Define<Guid, string, string>(
        LogLevel.Information, new EventId(1820, nameof(Moved)),
        "Relocated file {FileAssetId} from {OldKeyFingerprint} to {NewKeyFingerprint}.");
    private static readonly Action<ILogger, Guid, string, string, Exception?> FailedMove = LoggerMessage.Define<Guid, string, string>(
        LogLevel.Warning, new EventId(1821, nameof(FailedMove)),
        "Move of file {FileAssetId} to {NewKeyFingerprint} failed with {FailureType}. Checking for an unreferenced copy.");
    private static readonly Action<ILogger, Guid, string, string, Exception?> CompensationFailed = LoggerMessage.Define<Guid, string, string>(
        LogLevel.Error, new EventId(1822, nameof(CompensationFailed)),
        "File {FileAssetId} may have an orphan at {NewKeyFingerprint} after {FailureType}. Check object and quota reconciliation.");
    private static readonly Action<ILogger, Guid, string, string, Exception?> DeferredDelete = LoggerMessage.Define<Guid, string, string>(
        LogLevel.Warning, new EventId(1823, nameof(DeferredDelete)),
        "Cleanup of file {FileAssetId} at {OldKeyFingerprint} failed with {FailureType}. Durable delivery will retry.");
    private static readonly Action<ILogger, Guid, string, Exception?> DisposalFailed = LoggerMessage.Define<Guid, string>(
        LogLevel.Error, new EventId(1824, nameof(DisposalFailed)),
        "Disposing the failed transaction for file {FileAssetId} raised {FailureType}.");

    private static readonly Action<ILogger, Guid, Guid, string, Exception?> SnapshotDebt =
        LoggerMessage.Define<Guid, Guid, string>(LogLevel.Error, new EventId(1825, nameof(SnapshotDebt)),
            "File {FileAssetId} requires protected snapshot reconciliation for {Operation} after {FailureType}.");

    private readonly IUploadSnapshotStore? _snapshots;
    private readonly IUploadRetirementStore? _retirement;
    private readonly IOptions<UploadCleanupOptions>? _cleanup;
    private readonly IFileScanner? _scanner;
    private readonly IHostEnvironment? _environment;
    private readonly TimeProvider _clock;
    private readonly FilesDbContext _db;
    private readonly IStorageService _storage;
    private readonly IOutboxWriter _outbox;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenantAccessor;
    private readonly ILogger<FileStorageRelocator> _logger;

    public FileStorageRelocator(FilesDbContext db, IStorageService storage, IOutboxWriter outbox,
        IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor, ILogger<FileStorageRelocator> logger,
        IUploadSnapshotStore? snapshots = null, IUploadRetirementStore? retirement = null,
        IOptions<UploadCleanupOptions>? cleanup = null, IFileScanner? scanner = null,
        IHostEnvironment? environment = null, TimeProvider? clock = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        _tenantAccessor = tenantAccessor ?? throw new ArgumentNullException(nameof(tenantAccessor));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _snapshots = snapshots;
        _retirement = retirement;
        _cleanup = cleanup;
        _scanner = scanner;
        _environment = environment;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<FileAsset?> ApplyAsync(Guid fileAssetId, Func<FileAsset, bool> mutate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        cancellationToken.ThrowIfCancellationRequested();
        if (CurrentTenant() is not { } tenantId)
        {
            return null;
        }

        var execution = _db.Database.CreateExecutionStrategy();
        var outcome = await execution.ExecuteAsync(
            token => TryMoveAsync(fileAssetId, tenantId, mutate, token), cancellationToken).ConfigureAwait(false);

        if (outcome is { Asset: { } asset, Change: { } change })
        {
            var previous = change.OldStorageKey;
            Moved(_logger, fileAssetId, RelocationPolicy.Fingerprint(previous),
                RelocationPolicy.Fingerprint(asset.StorageKey), null);
            try
            {
                // Reacquire the lock. A later change may already have reversed this move.
                if (RelocationPolicy.Historical(previous))
                {
                    await RetireHistoricalAsync(change, CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    await DeleteIfUnreferencedAsync(fileAssetId, previous, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                DeferredDelete(_logger, fileAssetId, RelocationPolicy.Fingerprint(previous), error.GetType().Name, null);
            }
        }

        return outcome.Asset;
    }

    public Task DeleteIfUnreferencedAsync(Guid fileAssetId, string storageKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        cancellationToken.ThrowIfCancellationRequested();
        var tenantId = CurrentTenant() ?? throw new UnauthorizedAccessException("A verified file tenant is required.");
        return RetireAsync(fileAssetId, tenantId, storageKey, null, cancellationToken);
    }

    private string? CurrentTenant()
    {
        var selected = _tenantAccessor.MultiTenantContext.TenantInfo is { IsActive: true } tenant ? tenant.Id : null;
        return !string.IsNullOrWhiteSpace(selected) && selected.Equals(_db.TenantInfo?.Id, StringComparison.Ordinal)
            ? selected : null;
    }

    private async Task<MoveResult> TryMoveAsync(Guid id, string tenant, Func<FileAsset, bool> mutate,
        CancellationToken token)
    {
        var attempt = new MoveAttempt();
        try
        {
            return await UnderLockAsync(id, tenant, (row, ct) => DecideAsync(row, tenant, mutate, attempt, ct), token)
                .ConfigureAwait(false);
        }
        catch (Exception failure) when (attempt.Destination is not null)
        {
            FailedMove(_logger, id, RelocationPolicy.Fingerprint(attempt.Destination), failure.GetType().Name, null);
            var observed = await ResolveFailureAsync(id, tenant, attempt).ConfigureAwait(false);
            if (observed is not null && failure is not OperationCanceledException)
            {
                return new MoveResult(observed, attempt.Change);
            }

            throw;
        }
    }

    private async Task<MoveResult> DecideAsync(FileAsset? asset, string tenant, Func<FileAsset, bool> mutate,
        MoveAttempt attempt, CancellationToken token)
    {
        if (asset is null)
        {
            return new MoveResult(null, null);
        }

        var entry = _db.Entry(asset);
        var priorVisibility = asset.Visibility;
        var priorStamp = asset.UpdatedAtUtc;
        var source = asset.StorageKey;
        var previousRevision = FileGrant.Version(asset);
        if (!mutate(asset))
        {
            entry.CurrentValues.SetValues(entry.OriginalValues);
            return new MoveResult(asset, null);
        }

        entry.DetectChanges();
        if (asset.Visibility is not (Visibility.Public or Visibility.Private) ||
            entry.Properties.Any(property => property.IsModified &&
                property.Metadata.Name is not (nameof(FileAsset.Visibility) or nameof(FileAsset.UpdatedAtUtc))))
        {
            throw new InvalidOperationException("The relocation callback may only select a file visibility.");
        }

        var alreadyPlaced = StorageKeyBuilder.IsUnderVisibilityRoot(source, asset.Visibility);
        if (alreadyPlaced && priorVisibility == asset.Visibility)
        {
            await _db.SaveChangesAsync(token).ConfigureAwait(false);
            return new MoveResult(asset, null);
        }

        var path = RelocationPolicy.RequireCurrent(asset, tenant);
        var transfer = new RelocationTransfer(_storage, asset.SizeBytes, asset.ContentType);
        if (RelocationPolicy.Historical(source) && HistoricalProvider() is { } historical)
        {
            attempt.Generation = await historical.GenerationAsync(source, asset.SizeBytes, token).ConfigureAwait(false);
        }

        attempt.Digest = await transfer.DigestAsync(source, token).ConfigureAwait(false);
        var verified = await RelocationPolicy.VerifiedPublicationAsync(_storage, asset, tenant, priorVisibility,
            priorStamp, attempt.Digest, token).ConfigureAwait(false);
        var history = verified ? WriterHistory.CreateOnly : History(asset);
        var destination = RelocationPolicy.Placement(asset, history, attempt.Operation);
        var next = RelocationPolicy.Parse(destination, tenant);
        var snapshot = $"staging/tenants/{tenant}/snapshots/{asset.Id:N}/{attempt.Operation:N}/{path.FileName}";
        if (next.FileId != asset.Id || next.OwnerType != path.OwnerType ||
            (history == WriterHistory.Unknown && next.FileName == path.FileName) ||
            await ConflictingOwnerAsync(asset.Id, source, destination, snapshot, token).ConfigureAwait(false))
        {
            throw UploadBoundary.Unverified();
        }

        attempt.Source = source;
        attempt.PriorRevision = previousRevision;
        attempt.Destination = destination;
        await PublishAsync(asset.Id, tenant, history, snapshot, transfer, attempt, token).ConfigureAwait(false);
        RequireTenant(tenant);
        if (await ConflictingOwnerAsync(asset.Id, source, destination, snapshot, token).ConfigureAwait(false))
        {
            throw UploadBoundary.Unverified();
        }

        if (destination == source)
        {
            await _db.SaveChangesAsync(token).ConfigureAwait(false);
            return new MoveResult(asset, null);
        }

        if (next.FileName != asset.FileName)
        {
            entry.Property(file => file.FileName).CurrentValue = next.FileName;
        }

        asset.RelocateStorage(destination);
        // A soft-deleted projection still needs a durable reference for eventual restoration.
        // This internal event does not authorize reads or return the link through a client DTO.
        string? reference = null;
        if (asset.Visibility == Visibility.Public)
        {
            reference = _storage.BuildPublicUrl(destination);
            if (string.IsNullOrWhiteSpace(reference) || !FileAssetMapper.IsPublicReference(reference, destination))
            {
                throw UploadBoundary.Unverified();
            }
        }

        var change = attempt.Change = new FileStorageKeyChangedIntegrationEvent(
            attempt.Operation, _clock.GetUtcNow().UtcDateTime, tenant,
            Activity.Current?.Id ?? Guid.NewGuid().ToString("N"), "Files",
            asset.Id, asset.OwnerType, asset.OwnerId, source, destination, asset.Visibility, reference);

        await _db.SaveChangesAsync(token).ConfigureAwait(false);
        await _outbox.AddAsync(change, token).ConfigureAwait(false);
        attempt.SavedRevision = FileGrant.Version(asset);
        if (attempt.Generation is not null)
        {
            await RecordHistoricalMoveAsync(tenant, asset, change, attempt, token).ConfigureAwait(false);
        }

        RequireTenant(tenant);
        return new MoveResult(asset, change);
    }

    private Task<bool> ConflictingOwnerAsync(Guid id, string source, string destination, string snapshot,
        CancellationToken token) =>
        _db.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete])
            .AnyAsync(file => file.Id != id && (file.StorageKey == destination || file.StorageKey == source ||
                file.StorageKey == snapshot), token);

    private WriterHistory History(FileAsset asset) =>
        RelocationPolicy.Classify(asset, _cleanup?.Value, _clock.GetUtcNow());

    private void RequireTenant(string tenant)
    {
        if (CurrentTenant() != tenant)
        {
            throw new UnauthorizedAccessException("The selected file tenant has changed.");
        }
    }

    private async Task PublishAsync(Guid id, string tenant, WriterHistory history, string snapshot,
        RelocationTransfer transfer, MoveAttempt attempt, CancellationToken token)
    {
        var writer = _snapshots ?? throw UploadBoundary.Unverified();
        var source = attempt.Source;
        var candidate = source;
        var createdSnapshot = false;
        try
        {
            if (history != WriterHistory.CreateOnly)
            {
                RequireTenant(tenant);
                try
                {
                    createdSnapshot = await transfer.TryCreateAsync(writer, source, snapshot, token).ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    SnapshotDebt(_logger, id, attempt.Operation, error.GetType().Name, null);
                    throw;
                }
                if (!createdSnapshot)
                {
                    throw UploadBoundary.Unverified();
                }

                candidate = snapshot;
                await transfer.InspectAsync(snapshot, attempt.Digest, _scanner, _environment, token).ConfigureAwait(false);
            }

            RequireTenant(tenant);
            if (source != attempt.Destination)
            {
                await PlaceAsync(writer, transfer, candidate, history, attempt, token).ConfigureAwait(false);
            }

            // A previous destination can only be reused after independent exact-length equality checks.
            await transfer.VerifyAsync(attempt.Destination!, attempt.Digest, token).ConfigureAwait(false);
            await transfer.VerifyAsync(source, attempt.Digest, token).ConfigureAwait(false);
        }
        finally
        {
            if (createdSnapshot)
            {
                await DiscardAsync(writer, id, tenant, snapshot, attempt.Operation).ConfigureAwait(false);
            }
        }
    }

    private async Task PlaceAsync(IUploadSnapshotStore writer, RelocationTransfer transfer, string source,
        WriterHistory history, MoveAttempt attempt, CancellationToken token)
    {
        var target = attempt.Destination!;
        if (await RelocationTransfer.AbsentAsync(_storage, target, token).ConfigureAwait(false))
        {
            attempt.Unconfirmed = true;
            attempt.Created = await transfer.TryCreateAsync(writer, source, target, token).ConfigureAwait(false);
            attempt.Unconfirmed = false;
            if (attempt.Created)
            {
                return;
            }

            // A racing writer is not a previously observed recovery copy.
            throw UploadBoundary.Unverified();
        }

        if (history == WriterHistory.Unknown)
        {
            throw UploadBoundary.Unverified();
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031",
        Justification = "Record snapshot cleanup debt without replacing an admission or publication failure.")]
    private async Task DiscardAsync(IUploadSnapshotStore writer, Guid id, string tenant, string snapshot, Guid operation)
    {
        try
        {
            RequireTenant(tenant);
            await writer.RemoveStagingAsync(snapshot, CancellationToken.None).ConfigureAwait(false);
            if (!await RelocationTransfer.AbsentAsync(_storage, snapshot, CancellationToken.None).ConfigureAwait(false))
            {
                throw Deferred(id);
            }
        }
        catch (Exception error)
        {
            SnapshotDebt(_logger, id, operation, error.GetType().Name, null);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031",
        Justification = "Retain the original transactional failure if outcome checks or compensation fail.")]
    private async Task<FileAsset?> ResolveFailureAsync(Guid id, string tenant, MoveAttempt attempt)
    {
        try
        {
            if (attempt.SavedRevision is not null)
            {
                // A commit acknowledgement can be lost. Never compensate a committed destination.
                var observed = await UnderLockAsync(id, tenant, async (row, ct) =>
                {
                    if (row is not null && row.StorageKey == attempt.Destination &&
                        FileGrant.Version(row) == attempt.SavedRevision)
                    {
                        return row;
                    }

                    if (row is not null && row.StorageKey == attempt.Source &&
                        FileGrant.Version(row) == attempt.PriorRevision && attempt.ProofKey is { } proof &&
                        HistoricalProvider() is { } provider)
                    {
                        RequireTenant(tenant);
                        await provider.DiscardProofAsync(proof, ct).ConfigureAwait(false);
                    }

                    return null;
                }, CancellationToken.None).ConfigureAwait(false);
                if (observed is not null)
                {
                    return observed;
                }
            }

            if (attempt.Created)
            {
                await RetireAsync(id, tenant, attempt.Destination!, attempt, CancellationToken.None).ConfigureAwait(false);
            }
            else if (attempt.Unconfirmed)
            {
                CompensationFailed(_logger, id, RelocationPolicy.Fingerprint(attempt.Destination!), "Unconfirmed", null);
            }
        }
        catch (Exception error)
        {
            CompensationFailed(_logger, id, RelocationPolicy.Fingerprint(attempt.Destination!), error.GetType().Name, null);
        }

        return null;
    }

    private Task<bool> RetireAsync(Guid id, string tenant, string key, MoveAttempt? rollback, CancellationToken token)
    {
        var previous = RelocationPolicy.Parse(key, tenant);
        var strategy = _db.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(ct => UnderLockAsync(id, tenant, (row, inner) =>
            RetireLockedAsync(id, tenant, previous, row, rollback, inner), ct), token);
    }

    private async Task<bool> RetireLockedAsync(Guid id, string tenant, ManagedFilePath previous,
        FileAsset? row, MoveAttempt? rollback, CancellationToken token)
    {
        var key = previous.Key;
        // A later reversal, a restore, or a second row may already own the object.
        var rows = _db.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete]);
        if (await rows.AnyAsync(file => file.StorageKey == key, token).ConfigureAwait(false))
        {
            return false;
        }

        if (previous.FileId != id)
        {
            throw new UnauthorizedAccessException("The superseded key identifies another file.");
        }

        if (await RelocationTransfer.AbsentAsync(_storage, key, token).ConfigureAwait(false))
        {
            return true;
        }

        if (row is null || _retirement is null || RelocationPolicy.Historical(key) ||
            await rows.AnyAsync(file => file.Id != id && file.StorageKey == row.StorageKey, token).ConfigureAwait(false))
        {
            throw Deferred(id);
        }

        var active = RelocationPolicy.RequireCurrent(row, tenant);
        if (rollback is null)
        {
            if (!StorageKeyBuilder.IsUnderVisibilityRoot(row.StorageKey, row.Visibility) ||
                row.UpdatedAtUtc is null || !RelocationPolicy.SameLineage(previous, active))
            {
                throw Deferred(id);
            }
        }
        else if (!rollback.Created || rollback.Source != row.StorageKey || rollback.Destination != key ||
            FileGrant.Version(row) != rollback.PriorRevision)
        {
            throw Deferred(id);
        }

        var transfer = new RelocationTransfer(_storage, row.SizeBytes, row.ContentType);
        var digest = await transfer.DigestAsync(row.StorageKey, token).ConfigureAwait(false);
        if (rollback is null)
        {
            var protectedSource = await RelocationPolicy.VerifiedPublicationAsync(_storage, row, tenant,
                row.Visibility, row.UpdatedAtUtc, digest, token).ConfigureAwait(false);
            if ((protectedSource && active.FileName != previous.FileName) ||
                (!protectedSource && History(row) == WriterHistory.Unknown))
            {
                throw Deferred(id);
            }
        }
        else if (!digest.AsSpan().SequenceEqual(rollback.Digest.Span))
        {
            throw Deferred(id);
        }

        await transfer.VerifyAsync(key, digest, token).ConfigureAwait(false);
        await transfer.VerifyAsync(row.StorageKey, digest, token).ConfigureAwait(false);
        RequireTenant(tenant);
        if (await rows.AnyAsync(file => file.StorageKey == key, token).ConfigureAwait(false) ||
            !await _retirement.TryRetireAsync(key, row.SizeBytes, digest, token).ConfigureAwait(false) ||
            !await RelocationTransfer.AbsentAsync(_storage, key, token).ConfigureAwait(false))
        {
            throw Deferred(id);
        }

        return true;
    }

    private static InvalidOperationException Deferred(Guid id) =>
        new($"Retirement for file {id} requires verification or retry.");

    private async Task<TResult> UnderLockAsync<TResult>(Guid id, string tenantId,
        Func<FileAsset?, CancellationToken, Task<TResult>> action, CancellationToken cancellationToken)
    {
        _db.ChangeTracker.Clear();
        if (!tenantId.Equals(CurrentTenant(), StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("The selected file tenant has changed.");
        }

        var transaction = await _db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var committed = false;
        try
        {
            var row = await RowsForUpdate(id, tenantId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            var result = await action(row, cancellationToken).ConfigureAwait(false);
            RequireTenant(tenantId);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            committed = true;
            return result;
        }
        finally
        {
            _db.ChangeTracker.Clear();
            try
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception error) when (!committed)
            {
                DisposalFailed(_logger, id, error.GetType().Name, null);
            }
        }
    }

    private IQueryable<FileAsset> RowsForUpdate(Guid id, string tenantId)
    {
        // Keep the tenant predicate inside the PostgreSQL lock as well as the normal EF query filter.
        // Other providers are supported for single-writer execution.
        IQueryable<FileAsset> rows = _db.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL"
            ? _db.FileAssets.FromSql($"""
                SELECT * FROM "files"."FileAssets"
                WHERE "Id" = {id} AND "TenantId" = {tenantId}
                FOR UPDATE
                """)
            : _db.FileAssets.Where(file => file.Id == id);

        return rows.IgnoreQueryFilters([QueryFilters.SoftDelete]).AsTracking();
    }

    private sealed class MoveAttempt
    {
        internal Guid Operation { get; } = Guid.NewGuid();
        internal string Source { get; set; } = string.Empty;
        internal string? Destination { get; set; }
        internal string? PriorRevision { get; set; }
        internal string? SavedRevision { get; set; }
        internal FileStorageKeyChangedIntegrationEvent? Change { get; set; }
        internal string? Generation { get; set; }
        internal string? ProofKey { get; set; }
        internal ReadOnlyMemory<byte> Digest { get; set; }
        internal bool Created { get; set; }
        internal bool Unconfirmed { get; set; }
    }

    private sealed record MoveResult(FileAsset? Asset, FileStorageKeyChangedIntegrationEvent? Change);
}
