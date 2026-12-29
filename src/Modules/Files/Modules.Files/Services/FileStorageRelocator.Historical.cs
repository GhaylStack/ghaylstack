using System.Security.Cryptography;
using System.Text.Json;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Services.Delivery;
using GhaylStack.Modules.Files.Services.Uploads;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Files.Services;

public sealed partial class FileStorageRelocator
{
    private static readonly Action<ILogger, Guid, Guid, Exception?> HistoricalHold =
        LoggerMessage.Define<Guid, Guid>(LogLevel.Warning, new EventId(1826, nameof(HistoricalHold)),
            "Retained historical bytes for file {FileAssetId}. Move {Operation} has no recorded proof and requires reconciliation.");

    // Only the paired, unmetered provider may attest and retire a historical object.
    private IHistoricalRetirementStore? HistoricalProvider()
    {
        if (_cleanup?.Value is not { ExclusiveHistoricalWriters: true, CreateOnlyPendingUploads: true,
            EnforcedSinceUtc: { } cutover, MaximumGrantLifetime: { } lifetime,
            MaximumRequestDuration: { } duration, ClockSkewAllowance: { } skew } ||
            cutover == default || cutover > _clock.GetUtcNow() || lifetime <= TimeSpan.Zero ||
            duration <= TimeSpan.Zero || skew < TimeSpan.Zero || !ReferenceEquals(_retirement, _snapshots))
        {
            return null;
        }

        // An impossible drain deadline can never become eligible on a later delivery.
        var available = DateTimeOffset.MaxValue - cutover;
        return available > lifetime && available - lifetime > duration && available - lifetime - duration > skew
            ? _retirement as IHistoricalRetirementStore : null;
    }

    private static string BuildProofKey(string tenant, Guid asset, Guid operation) =>
        $"staging/tenants/{tenant}/retirements/{asset:N}/{operation:N}/proof.json";

    // Even a valid publication receipt is evidence of another lifecycle. A legacy pending PUT
    // promoted by finalization must never be mistaken for the predecessor of a visibility move.
    private Task<bool> NoPublicationAsync(string tenant, Guid id, CancellationToken token) =>
        RelocationTransfer.AbsentAsync(_storage, new UploadPath(tenant, id, string.Empty, string.Empty, 0, false).Receipt,
            token);

    private async Task RecordHistoricalMoveAsync(string tenant, FileAsset row,
        FileStorageKeyChangedIntegrationEvent change, MoveAttempt attempt, CancellationToken token)
    {
        var provider = HistoricalProvider() ?? throw Deferred(row.Id);
        var source = change.OldStorageKey;
        var proof = BuildProofKey(tenant, row.Id, change.Id);
        RequireTenant(tenant);
        if (row.UploadDeadline is not null || string.IsNullOrWhiteSpace(row.CreatedByUserId) ||
            !await NoPublicationAsync(tenant, row.Id, token).ConfigureAwait(false) ||
            await ConflictingOwnerAsync(row.Id, source, row.StorageKey, proof, token).ConfigureAwait(false) ||
            await provider.GenerationAsync(source, row.SizeBytes, token).ConfigureAwait(false) != attempt.Generation)
        {
            throw Deferred(row.Id);
        }

        // The protected proof is written before the transaction can commit. An orphan proof
        // cannot authorize retirement without its exact committed successor and outbox event.
        var successor = await provider.SuccessorGenerationAsync(row.StorageKey, row.SizeBytes, token)
            .ConfigureAwait(false) ?? throw Deferred(row.Id);
        var payload = ProofPayload(change, row, attempt.Generation!, successor, attempt.Digest);
        RequireTenant(tenant);
        try
        {
            if (!await provider.TrySaveProofAsync(proof, payload, token).ConfigureAwait(false))
            {
                throw Deferred(row.Id);
            }

            attempt.ProofKey = proof;
            await new RelocationTransfer(_storage, payload.Length, HistoricalObject.ProofMedia)
                .VerifyAsync(proof, SHA256.HashData(payload), token).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            // An unacknowledged write may exist, but is never ours to compensate speculatively.
            SnapshotDebt(_logger, row.Id, change.Id, error.GetType().Name, null);
            throw;
        }
    }

    internal Task RetireHistoricalAsync(FileStorageKeyChangedIntegrationEvent change, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var tenant = CurrentTenant() ?? throw new UnauthorizedAccessException("A verified file tenant is required.");
        var previous = RelocationPolicy.Parse(change.OldStorageKey, tenant);
        if (tenant != change.TenantId || !RelocationPolicy.Historical(previous.Key) ||
            change.Id == Guid.Empty || change.Id == change.FileAssetId || change.Source != "Files" ||
            previous.FileId != change.FileAssetId || change.OccurredOnUtc == default ||
            string.IsNullOrWhiteSpace(change.CorrelationId))
        {
            throw new UnauthorizedAccessException("Invalid historical move identity.");
        }

        var strategy = _db.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(ct => UnderLockAsync(change.FileAssetId, tenant, (row, inner) =>
            RetireHistoricalLockedAsync(tenant, change, previous, row, inner), ct), token);
    }

    private async Task<bool> RetireHistoricalLockedAsync(string tenant, FileStorageKeyChangedIntegrationEvent change,
        ManagedFilePath previous, FileAsset? row, CancellationToken token)
    {
        var id = change.FileAssetId;
        var source = previous.Key;
        var proof = BuildProofKey(tenant, id, change.Id);
        var rows = _db.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete]);
        if (await rows.AnyAsync(file => file.StorageKey == source, token).ConfigureAwait(false))
        {
            return false;
        }

        var absent = await RelocationTransfer.AbsentAsync(_storage, source, token).ConfigureAwait(false);
        if (await RelocationTransfer.AbsentAsync(_storage, proof, token).ConfigureAwait(false))
        {
            // Old events and moves made without enrollment cannot acquire evidence retrospectively.
            // A read failure still escapes so the outbox can retry an uncertain observation.
            if (!absent)
            {
                HistoricalHold(_logger, id, change.Id, null);
            }

            return absent;
        }

        var provider = HistoricalProvider();
        if (provider is null || row is null || row.StorageKey != change.NewStorageKey ||
            row.Visibility != change.Visibility || row.OwnerType != change.OwnerType || row.OwnerId != change.OwnerId ||
            row.UploadDeadline is not null || string.IsNullOrWhiteSpace(row.CreatedByUserId) ||
            row.UpdatedAtUtc is not { } stamp || stamp <= row.CreatedAtUtc ||
            !StorageKeyBuilder.IsUnderVisibilityRoot(row.StorageKey, row.Visibility) ||
            !RelocationPolicy.SameLineage(previous, RelocationPolicy.RequireCurrent(row, tenant)) ||
            !HistoricalDrainComplete(row) ||
            await ConflictingOwnerAsync(id, source, row.StorageKey, proof, token).ConfigureAwait(false) ||
            !await NoPublicationAsync(tenant, id, token).ConfigureAwait(false))
        {
            throw Deferred(id);
        }

        var successor = await provider.SuccessorGenerationAsync(row.StorageKey, row.SizeBytes, token)
            .ConfigureAwait(false) ?? throw Deferred(id);
        var transfer = new RelocationTransfer(_storage, row.SizeBytes, row.ContentType);
        var digest = await transfer.DigestAsync(row.StorageKey, token).ConfigureAwait(false);
        var generation = await ReadGenerationAsync(proof, change, row, successor, digest, token).ConfigureAwait(false);
        if (!absent)
        {
            await transfer.VerifyAsync(source, digest, token).ConfigureAwait(false);
        }

        await transfer.VerifyAsync(row.StorageKey, digest, token).ConfigureAwait(false);
        if (await provider.SuccessorGenerationAsync(row.StorageKey, row.SizeBytes, token).ConfigureAwait(false) != successor ||
            await rows.AnyAsync(file => file.StorageKey == source || file.StorageKey == proof ||
            file.Id != id && file.StorageKey == row.StorageKey, token).ConfigureAwait(false))
        {
            throw Deferred(id);
        }

        RequireTenant(tenant);
        if (!HistoricalDrainComplete(row) || HistoricalProvider() != provider ||
            !absent && !await provider.TryRetireHistoricalAsync(source, generation, row.SizeBytes, digest, token)
                .ConfigureAwait(false) ||
            !await RelocationTransfer.AbsentAsync(_storage, source, token).ConfigureAwait(false))
        {
            throw Deferred(id);
        }

        // A crash after source deletion can be replayed using the recorded generation.
        RequireTenant(tenant);
        await provider.DiscardProofAsync(proof, token).ConfigureAwait(false);
        if (!await RelocationTransfer.AbsentAsync(_storage, proof, token).ConfigureAwait(false))
        {
            throw Deferred(id);
        }

        return true;
    }

    private bool HistoricalDrainComplete(FileAsset row) =>
        RelocationPolicy.Classify(row, _cleanup?.Value, _clock.GetUtcNow(), historicalSource: true) ==
            WriterHistory.Drained;

    private byte[] ProofPayload(FileStorageKeyChangedIntegrationEvent change, FileAsset row, string generation,
        string successor, ReadOnlyMemory<byte> digest)
    {
        var policy = _cleanup!.Value;
        var binding = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Schema = 1, change.Id, Occurred = change.OccurredOnUtc.Ticks, change.TenantId,
            change.Source, change.CorrelationId, change.FileAssetId, change.OwnerType, change.OwnerId,
            change.OldStorageKey, change.NewStorageKey, change.Visibility, change.NewPublicUrl,
            Revision = FileGrant.Version(row), row.IsDeleted, Deleted = row.DeletedOnUtc?.UtcTicks, row.DeletedBy,
            row.Status, row.ScanStatus, generation, successor, Digest = Convert.ToHexStringLower(digest.Span),
            Cutover = policy.EnforcedSinceUtc?.UtcTicks, Lifetime = policy.MaximumGrantLifetime?.Ticks,
            Duration = policy.MaximumRequestDuration?.Ticks, Skew = policy.ClockSkewAllowance?.Ticks
        });
        return JsonSerializer.SerializeToUtf8Bytes(new[] { generation, Convert.ToHexStringLower(SHA256.HashData(binding)) });
    }

    private async Task<string> ReadGenerationAsync(string proof, FileStorageKeyChangedIntegrationEvent change,
        FileAsset row, string successor, ReadOnlyMemory<byte> digest, CancellationToken token)
    {
        var read = await _storage.DownloadAsync(proof, token).ConfigureAwait(false) ?? throw Deferred(row.Id);
        await using var lifetime = read.Stream.ConfigureAwait(false);
        if (read.ContentLength is not (> 0 and <= HistoricalObject.ProofLimit) || read.FileName != "proof.json" ||
            !HistoricalObject.ProofMedia.Equals(read.ContentType, StringComparison.OrdinalIgnoreCase))
        {
            throw Deferred(row.Id);
        }

        var body = new byte[(int)read.ContentLength.Value + 1];
        var length = await read.Stream.ReadAtLeastAsync(body, body.Length, false, token).ConfigureAwait(false);
        if (length != body.Length - 1 ||
            JsonSerializer.Deserialize<string[]>(body.AsSpan(0, length)) is not [string generation, _])
        {
            throw Deferred(row.Id);
        }

        HistoricalObject.RequireGeneration(generation);
        var expected = ProofPayload(change, row, generation, successor, digest);
        if (!CryptographicOperations.FixedTimeEquals(expected, body.AsSpan(0, length)))
        {
            throw Deferred(row.Id);
        }

        return generation;
    }
}
