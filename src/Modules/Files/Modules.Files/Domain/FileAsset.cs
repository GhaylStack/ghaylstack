using System.Net;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain.Events;
using GhaylStack.Modules.Files.Localization;

namespace GhaylStack.Modules.Files.Domain;

public sealed class FileAsset : AggregateRoot<Guid>, ISoftDeletable
{
    private FileAsset()
    {
    }

    public string OwnerType { get; private set; } = string.Empty;
    public Guid? OwnerId { get; private set; }
    public string FileName { get; private set; } = string.Empty;
    public string OriginalFileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public string StorageKey { get; private set; } = string.Empty;
    public Visibility Visibility { get; private set; }
    public FileAssetStatus Status { get; private set; }
    public ScanStatus ScanStatus { get; private set; }
    public DateTimeOffset? UploadDeadline { get; private set; }
    public string CreatedByUserId { get; private set; } = string.Empty;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTimeOffset? DeletedOnUtc { get; private set; }
    public string? DeletedBy { get; private set; }

    public static FileAsset CreatePending(Guid id, string ownerType, Guid? ownerId, string originalFileName,
        string sanitizedFileName, string contentType, long declaredSizeBytes, string storageKey, Visibility visibility,
        string createdByUserId, DateTimeOffset uploadDeadline)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerType);
        ArgumentException.ThrowIfNullOrWhiteSpace(originalFileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(sanitizedFileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(createdByUserId);
        if (declaredSizeBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(declaredSizeBytes), "Declared size must be positive.");
        }

        return new FileAsset
        {
            Id = id == Guid.Empty ? Guid.CreateVersion7() : id,
            OwnerType = ownerType,
            OwnerId = ownerId,
            FileName = sanitizedFileName,
            OriginalFileName = originalFileName,
            ContentType = contentType,
            SizeBytes = declaredSizeBytes,
            StorageKey = storageKey,
            Visibility = visibility,
            Status = FileAssetStatus.PendingUpload,
            ScanStatus = ScanStatus.NotScanned,
            UploadDeadline = uploadDeadline,
            CreatedByUserId = createdByUserId,
            CreatedAtUtc = DateTime.UtcNow
        };
    }

    public void MarkAvailable(long actualSize, ScanStatus scanResult)
    {
        if (Status != FileAssetStatus.PendingUpload)
        {
            throw new CustomException($"Cannot finalize file in status {Status}.", errors: null, HttpStatusCode.Conflict)
                .Localized<FilesResources>("Files.CannotFinalizeInStatus", Status);
        }

        if (actualSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(actualSize), "Actual size must be positive.");
        }

        if (scanResult is not (ScanStatus.Clean or ScanStatus.Infected))
        {
            throw new CustomException("The protected upload could not be verified.", errors: null,
                HttpStatusCode.ServiceUnavailable);
        }

        AdvanceRevision();
        Status = scanResult == ScanStatus.Clean ? FileAssetStatus.Available : FileAssetStatus.Quarantined;
        SizeBytes = actualSize;
        ScanStatus = scanResult;
        UploadDeadline = null;
        AddDomainEvent(DomainEvent.Create((id, now) =>
            new FileFinalizedDomainEvent(Id, OwnerType, OwnerId, Status, id, now)));
    }

    public void Restore()
    {
        if (IsDeleted)
        {
            AdvanceRevision();
            IsDeleted = false;
            DeletedOnUtc = null;
            DeletedBy = null;
        }
    }

    public void ChangeVisibility(Visibility next)
    {
        if (Status != FileAssetStatus.Available)
        {
            throw new CustomException($"Cannot change visibility while file is in status {Status}.",
                errors: null, HttpStatusCode.Conflict)
                .Localized<FilesResources>("Files.CannotChangeVisibilityInStatus", Status);
        }

        if (Visibility != next)
        {
            AdvanceRevision();
            Visibility = next;
        }
    }

    public void RelocateStorage(string newStorageKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newStorageKey);
        if (!string.Equals(StorageKey, newStorageKey, StringComparison.Ordinal))
        {
            AdvanceRevision();
            StorageKey = newStorageKey;
        }
    }

    private void AdvanceRevision()
    {
        // A previous grant must stay invalid even after an immediate reversal or a clock rollback.
        const long precision = TimeSpan.TicksPerMicrosecond;
        var last = Math.Max(CreatedAtUtc.Ticks, UpdatedAtUtc.GetValueOrDefault().Ticks);
        var minimum = (last + precision - 1) / precision + 1;
        var next = Math.Max(minimum, DateTime.UtcNow.Ticks / precision);
        UpdatedAtUtc = new DateTime(next * precision, DateTimeKind.Utc);
    }
}
