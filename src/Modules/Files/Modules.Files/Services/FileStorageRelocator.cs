using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Files.Services;

/// <summary>
/// Moves an object between visibility roots while preserving a recoverable copy.
/// The caller authorizes the change. The decision runs under the asset lock and can be retried.
/// </summary>
public sealed class FileStorageRelocator
{
    private static readonly SearchValues<char> InvalidKeyCharacters = SearchValues.Create("\\:%?#<>\"|*");
    private static readonly Action<ILogger, Guid, string, string, Exception?> Moved = LoggerMessage.Define<Guid, string, string>(
        LogLevel.Information, new EventId(1820, nameof(Moved)),
        "Relocated file {FileAssetId} from {OldStorageKey} to {NewStorageKey}.");
    private static readonly Action<ILogger, Guid, string, string, Exception?> FailedMove = LoggerMessage.Define<Guid, string, string>(
        LogLevel.Warning, new EventId(1821, nameof(FailedMove)),
        "Move of file {FileAssetId} to {NewStorageKey} failed with {FailureType}. Checking for an unreferenced copy.");
    private static readonly Action<ILogger, Guid, string, string, Exception?> CompensationFailed = LoggerMessage.Define<Guid, string, string>(
        LogLevel.Error, new EventId(1822, nameof(CompensationFailed)),
        "File {FileAssetId} may have an orphan at {NewStorageKey} after {FailureType}. Check object and quota reconciliation.");
    private static readonly Action<ILogger, Guid, string, string, Exception?> DeferredDelete = LoggerMessage.Define<Guid, string, string>(
        LogLevel.Warning, new EventId(1823, nameof(DeferredDelete)),
        "Cleanup of file {FileAssetId} at {OldStorageKey} failed with {FailureType}. Durable delivery will retry.");
    private static readonly Action<ILogger, Guid, string, Exception?> DisposalFailed = LoggerMessage.Define<Guid, string>(
        LogLevel.Error, new EventId(1824, nameof(DisposalFailed)),
        "Disposing the failed transaction for file {FileAssetId} raised {FailureType}.");

    private readonly FilesDbContext _db;
    private readonly IStorageService _storage;
    private readonly IOutboxWriter _outbox;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenantAccessor;
    private readonly ILogger<FileStorageRelocator> _logger;

    public FileStorageRelocator(FilesDbContext db, IStorageService storage, IOutboxWriter outbox,
        IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor, ILogger<FileStorageRelocator> logger)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _outbox = outbox ?? throw new ArgumentNullException(nameof(outbox));
        _tenantAccessor = tenantAccessor ?? throw new ArgumentNullException(nameof(tenantAccessor));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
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

        if (outcome is { Asset: { } asset, PreviousKey: { } previous })
        {
            Moved(_logger, fileAssetId, previous, asset.StorageKey, null);
            try
            {
                // Reacquire the lock. A later change may already have reversed this move.
                await DeleteIfUnreferencedAsync(fileAssetId, previous, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                DeferredDelete(_logger, fileAssetId, previous, error.GetType().Name, null);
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
        var selected = _tenantAccessor.MultiTenantContext.TenantInfo?.Id;
        return !string.IsNullOrWhiteSpace(selected) && selected.Equals(_db.TenantInfo?.Id, StringComparison.Ordinal)
            ? selected : null;
    }

    private async Task<MoveResult> TryMoveAsync(Guid id, string tenantId, Func<FileAsset, bool> mutate,
        CancellationToken cancellationToken)
    {
        // A new attempt owns only the copy it started after observing an absent destination.
        var copy = new CopyAttempt();
        try
        {
            return await UnderLockAsync(id, tenantId, (asset, token) =>
                DecideAsync(asset, tenantId, mutate, copy, token), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (copy.Destination is not null)
        {
            FailedMove(_logger, id, copy.Destination, error.GetType().Name, null);
            await CompensateAsync(id, tenantId, copy).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<MoveResult> DecideAsync(FileAsset? asset, string tenantId, Func<FileAsset, bool> mutate,
        CopyAttempt copy, CancellationToken cancellationToken)
    {
        if (asset is null)
        {
            return new MoveResult(null, null);
        }

        var previous = asset.StorageKey;
        if (!mutate(asset))
        {
            var entry = _db.Entry(asset);
            entry.CurrentValues.SetValues(entry.OriginalValues);
            return new MoveResult(asset, null);
        }

        if (asset.StorageKey != previous || asset.Visibility is not (Visibility.Public or Visibility.Private))
        {
            throw new InvalidOperationException("The decision must leave key selection to the file relocator.");
        }

        var destination = StorageKeyBuilder.ForVisibility(previous, asset.Visibility);
        if (destination == previous)
        {
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return new MoveResult(asset, null);
        }

        if (asset.Status != FileAssetStatus.Available)
        {
            throw new InvalidOperationException("Only available files can be relocated.");
        }

        RequireKey(previous, tenantId, asset.Id);
        RequireKey(destination, tenantId, asset.Id);
        await EnsureCopyAsync(previous, destination, copy, cancellationToken).ConfigureAwait(false);
        asset.RelocateStorage(destination);
        var change = new FileStorageKeyChangedIntegrationEvent(
            Guid.NewGuid(), DateTime.UtcNow, tenantId,
            Activity.Current?.Id ?? Guid.NewGuid().ToString("N"), "Files",
            asset.Id, asset.OwnerType, asset.OwnerId, previous, destination, asset.Visibility,
            asset.Visibility == Visibility.Public ? _storage.BuildPublicUrl(destination) : null);

        // The scoped event writer enlists through the shared connection and ambient transaction registry.
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await _outbox.AddAsync(change, cancellationToken).ConfigureAwait(false);
        return new MoveResult(asset, previous);
    }

    private async Task EnsureCopyAsync(string previous, string destination, CopyAttempt copy,
        CancellationToken cancellationToken)
    {
        if (await _storage.ExistsAsync(destination, cancellationToken).ConfigureAwait(false))
        {
            // Never replace a pre-existing object, even if an earlier attempt appears to have created it.
            await RequireEqualBytesAsync(previous, destination, cancellationToken).ConfigureAwait(false);
            return;
        }

        copy.SourceIfUnconfirmed = previous;
        copy.Destination = destination;
        await _storage.CopyAsync(previous, destination, cancellationToken).ConfigureAwait(false);
        copy.SourceIfUnconfirmed = null;
        var head = await _storage.HeadObjectAsync(destination, cancellationToken).ConfigureAwait(false);
        if (head is null || head.SizeBytes != await _storage.GetSizeAsync(previous, cancellationToken).ConfigureAwait(false))
        {
            throw new IOException("The destination copy could not be verified.");
        }
    }

    private async Task RequireEqualBytesAsync(string sourceKey, string destinationKey, CancellationToken cancellationToken)
    {
        var source = await _storage.DownloadAsync(sourceKey, cancellationToken).ConfigureAwait(false)
            ?? throw new FileNotFoundException("The original file is missing.");
        await using var sourceLease = source.Stream.ConfigureAwait(false);
        var destination = await _storage.DownloadAsync(destinationKey, cancellationToken).ConfigureAwait(false)
            ?? throw new FileNotFoundException("The existing destination is missing.");
        await using var destinationLease = destination.Stream.ConfigureAwait(false);

        const int block = 64 * 1024;
        var left = new byte[block];
        var right = new byte[block];
        int count;
        do
        {
            count = await source.Stream.ReadAtLeastAsync(left, block, false, cancellationToken).ConfigureAwait(false);
            var received = await destination.Stream.ReadAtLeastAsync(right, block, false, cancellationToken)
                .ConfigureAwait(false);
            if (count != received || !left.AsSpan(0, count).SequenceEqual(right.AsSpan(0, received)))
            {
                throw new IOException("The existing destination differs from the original file.");
            }
        }
        while (count == block);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031",
        Justification = "A failed compensation must preserve the original move exception, including cancellation.")]
    private async Task CompensateAsync(Guid id, string tenantId, CopyAttempt copy)
    {
        try
        {
            // A commit failure can be ambiguous. Recheck references in a new transaction before touching bytes.
            await RetireAsync(id, tenantId, copy.Destination!, copy.SourceIfUnconfirmed, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception error)
        {
            CompensationFailed(_logger, id, copy.Destination!, error.GetType().Name, null);
        }
    }

    private Task<bool> RetireAsync(Guid id, string tenantId, string key, string? compareWith,
        CancellationToken cancellationToken)
    {
        var embeddedId = RequireKey(key, tenantId);
        var strategy = _db.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(token => UnderLockAsync(id, tenantId, async (_, ct) =>
        {
            // A different file, including a restorable one, can still own this key.
            if (await _db.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete])
                    .AnyAsync(file => file.StorageKey == key, ct).ConfigureAwait(false))
            {
                return false;
            }

            if (embeddedId != id)
            {
                throw new UnauthorizedAccessException("The object key refers to another file.");
            }

            if (!await _storage.ExistsAsync(key, ct).ConfigureAwait(false))
            {
                return false;
            }

            if (compareWith is not null)
            {
                // The copy call failed before acknowledging publication. Keep any unrelated object.
                await RequireEqualBytesAsync(compareWith, key, ct).ConfigureAwait(false);
            }

            await _storage.RemoveAsync(key, ct).ConfigureAwait(false);
            if (await _storage.ExistsAsync(key, ct).ConfigureAwait(false))
            {
                throw new InvalidOperationException($"Storage still contains '{key}' for file {id}.");
            }

            return true;
        }, token), cancellationToken);
    }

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

    private static Guid RequireKey(string storageKey, string tenantId, Guid? id = null)
    {
        var parts = storageKey.Split('/');
        var start = parts[0] is "public" or "private" ? 1 : 0;
        if (parts.Length != start + 7 || parts[start] != "tenants" ||
            !parts[start + 1].Equals(tenantId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("The storage key does not belong to the selected tenant.");
        }

        if (storageKey.AsSpan().IndexOfAny(InvalidKeyCharacters) >= 0 ||
            parts.Any(part => string.IsNullOrWhiteSpace(part) || part[^1] is '.' or ' ' || part.Any(char.IsControl)) ||
            parts[^4].Length != 4 || !parts[^4].All(char.IsAsciiDigit) ||
            parts[^3].Length != 2 || !int.TryParse(parts[^3], NumberStyles.None,
                CultureInfo.InvariantCulture, out var month) || month is < 1 or > 12 ||
            !Guid.TryParseExact(parts[^2], "N", out var embeddedId) || (id.HasValue && embeddedId != id.Value))
        {
            throw new ArgumentException("Invalid file object key.", nameof(storageKey));
        }

        return embeddedId;
    }

    private sealed class CopyAttempt
    {
        internal string? Destination { get; set; }
        internal string? SourceIfUnconfirmed { get; set; }
    }

    private sealed record MoveResult(FileAsset? Asset, string? PreviousKey);
}
