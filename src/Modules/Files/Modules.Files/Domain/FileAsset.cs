using System;
using System.Net;
using System.Runtime.CompilerServices;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain.Events;
using GhaylStack.Modules.Files.Localization;

namespace GhaylStack.Modules.Files.Domain;

public sealed class FileAsset : AggregateRoot<Guid>, ISoftDeletable
{
    private FileAsset() { }

    public string OwnerType { get; private set; } = string.Empty;
    public Guid? OwnerId { get; private set; }
    public string CreatedByUserId { get; private set; } = string.Empty;

    public string FileName { get; private set; } = string.Empty;
    public string OriginalFileName { get; private set; } = string.Empty;
    public string StorageKey { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }

    public Visibility Visibility { get; private set; }
    public FileAssetStatus Status { get; private set; }
    public ScanStatus ScanStatus { get; private set; }
    public DateTimeOffset? UploadDeadline { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTimeOffset? DeletedOnUtc { get; private set; }
    public string? DeletedBy { get; private set; }

    public static FileAsset CreatePending(
        Guid id,
        string ownerType,
        Guid? ownerId,
        string originalFileName,
        string sanitizedFileName,
        string contentType,
        long declaredSizeBytes,
        string storageKey,
        Visibility visibility,
        string createdByUserId,
        DateTimeOffset uploadDeadline)
    {
        // Initializers run in order. The first invalid text precedes any size error.
        return new FileAsset
        {
            OwnerType = RequiredText(ownerType),
            OriginalFileName = RequiredText(originalFileName),
            FileName = RequiredText(sanitizedFileName),
            ContentType = RequiredText(contentType),
            StorageKey = RequiredText(storageKey),
            CreatedByUserId = RequiredText(createdByUserId),
            SizeBytes = declaredSizeBytes > 0
                ? declaredSizeBytes
                : throw new ArgumentOutOfRangeException(nameof(declaredSizeBytes), "Declared size must be positive."),

            Id = id == Guid.Empty ? Guid.CreateVersion7() : id,
            OwnerId = ownerId,
            UploadDeadline = uploadDeadline,
            Visibility = visibility,
            Status = FileAssetStatus.PendingUpload,
            ScanStatus = ScanStatus.NotScanned,
            CreatedAtUtc = DateTime.UtcNow
        };
    }

    public void MarkAvailable(long actualSize, ScanStatus scanResult)
    {
        if (Status != FileAssetStatus.PendingUpload)
        {
            throw Conflict($"Cannot finalize file in status {Status}.")
                .Localized<FilesResources>("Files.CannotFinalizeInStatus", Status);
        }

        if (actualSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(actualSize), "Actual size must be positive.");
        }

        var outcome = scanResult switch
        {
            ScanStatus.Clean => FileAssetStatus.Available,
            ScanStatus.Infected => FileAssetStatus.Quarantined,
            _ => throw new CustomException(
                "The protected upload could not be verified.", errors: null, HttpStatusCode.ServiceUnavailable)
        };

        var revision = NextRevision();
        var finalized = DomainEvent.Create((eventId, occurredOnUtc) =>
            new FileFinalizedDomainEvent(Id, OwnerType, OwnerId, outcome, eventId, occurredOnUtc));

        SizeBytes = actualSize;
        ScanStatus = scanResult;
        Status = outcome;
        UploadDeadline = null;
        UpdatedAtUtc = revision;
        AddDomainEvent(finalized);
    }

    public void ChangeVisibility(Visibility next)
    {
        if (Status != FileAssetStatus.Available)
        {
            throw Conflict($"Cannot change visibility while file is in status {Status}.")
                .Localized<FilesResources>("Files.CannotChangeVisibilityInStatus", Status);
        }

        if (next != Visibility)
        {
            UpdatedAtUtc = NextRevision();
            Visibility = next;
        }
    }

    public void RelocateStorage(string newStorageKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newStorageKey);
        if (!string.Equals(StorageKey, newStorageKey, StringComparison.Ordinal))
        {
            UpdatedAtUtc = NextRevision();
            StorageKey = newStorageKey;
        }
    }

    public void Restore()
    {
        if (!IsDeleted)
        {
            return;
        }

        UpdatedAtUtc = NextRevision();
        IsDeleted = false;
        DeletedOnUtc = null;
        DeletedBy = null;
    }

    private static CustomException Conflict(string message) =>
        new CustomException(message, errors: null, HttpStatusCode.Conflict);

    private DateTime NextRevision()
    {
        const long unit = TimeSpan.TicksPerMicrosecond;
        long now = DateTime.UtcNow.Ticks;
        long prior = Math.Max(CreatedAtUtc.Ticks, UpdatedAtUtc.GetValueOrDefault().Ticks);

        // Leave a full microsecond beyond even a rounded-up prior timestamp.
        long priorCeiling = (prior + unit - 1) / unit;
        long revision = Math.Max(now / unit, priorCeiling + 1);
        return new DateTime(revision * unit, DateTimeKind.Utc);
    }

    private static string RequiredText(
        string value, [CallerArgumentExpression(nameof(value))] string? parameterName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        return value;
    }
}
