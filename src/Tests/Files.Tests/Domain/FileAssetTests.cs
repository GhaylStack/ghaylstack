using System;
using System.Net;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Domain.Events;
using GhaylStack.Modules.Files.Localization;

namespace Files.Tests.Domain;

public sealed class FileAssetTests
{
    private const string ProductKey = "tenants/t/product/2026/05/abc/x.png";

    private sealed record Upload
    {
        public Guid Id { get; init; } = Guid.NewGuid();
        public string OwnerType { get; init; } = "Product";
        public Guid? OwnerId { get; init; } = Guid.NewGuid();
        public string Original { get; init; } = "x.png";
        public string Sanitized { get; init; } = "x.png";
        public string ContentType { get; init; } = "image/png";
        public long Size { get; init; } = 1024;
        public string Key { get; init; } = ProductKey;
        public Visibility Visibility { get; init; } = Visibility.Public;
        public string Uploader { get; init; } = "user-1";
        public DateTimeOffset Deadline { get; init; } = DateTimeOffset.UtcNow.AddMinutes(15);

        public FileAsset Open() => FileAsset.CreatePending(
            Id, OwnerType, OwnerId, Original, Sanitized, ContentType,
            Size, Key, Visibility, Uploader, Deadline);
    }

    [Fact]
    public void CreatePending_Should_StartInPendingUpload()
    {
        var request = new Upload();
        var start = DateTime.UtcNow;
        var asset = request.Open();

        Assert.InRange(asset.CreatedAtUtc, start, DateTime.UtcNow);
        Assert.Equal(DateTimeKind.Utc, asset.CreatedAtUtc.Kind);
        Assert.Equal(FileAssetStatus.PendingUpload, asset.Status);
        Assert.Equal(ScanStatus.NotScanned, asset.ScanStatus);
        Assert.Equal(1024L, asset.SizeBytes);
        Assert.Equal(request.Deadline, asset.UploadDeadline);
        Assert.Equal(Visibility.Public, asset.Visibility);
        Assert.Equal(request.Id, asset.Id);
        Assert.Equal(request.OwnerId, asset.OwnerId);
        Assert.Equal("Product", asset.OwnerType);
        Assert.Equal("user-1", asset.CreatedByUserId);
        Assert.Equal("x.png", asset.FileName);
        Assert.Equal("x.png", asset.OriginalFileName);
        Assert.Equal(ProductKey, asset.StorageKey);
        Assert.Equal("image/png", asset.ContentType);
        Assert.Null(asset.UpdatedAtUtc);
        Assert.False(asset.IsDeleted);
        Assert.Null(asset.DeletedBy);
        Assert.Null(asset.DeletedOnUtc);
        Assert.Empty(asset.DomainEvents);
    }

    [Fact]
    public void CreatePending_Should_GenerateIdWhenEmpty()
    {
        var pdf = new Upload
        {
            Id = Guid.Empty,
            OwnerId = null,
            OwnerType = "MyFiles",
            Original = "report.pdf",
            Sanitized = "report.pdf",
            Key = "tenants/t/myfiles/report.pdf",
            ContentType = "application/pdf",
            Size = 100,
            Visibility = Visibility.Private,
            Deadline = DateTimeOffset.UtcNow.AddMinutes(1)
        };
        var first = pdf.Open();
        var second = pdf.Open();

        Assert.NotEqual(Guid.Empty, first.Id);
        Assert.Equal(7, first.Id.Version);
        Assert.Equal(0x80, first.Id.ToByteArray()[8] & 0xC0);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Null(first.OwnerId);
        Assert.Equal(pdf.Deadline, first.UploadDeadline);
        Assert.Equal(Visibility.Private, first.Visibility);
        Assert.Equal(100L, first.SizeBytes);
    }

    [Fact]
    public void CreatePending_Should_RejectNegativeSize() =>
        AssertInvalidDeclaration(new Upload { Size = -1, OwnerId = null });

    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(0L)]
    public void Declaration_must_be_positive(long size) =>
        AssertInvalidDeclaration(new Upload { Size = size });

    private static void AssertInvalidDeclaration(Upload request)
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>("declaredSizeBytes", () => request.Open());
        var expected = new ArgumentOutOfRangeException(error.ParamName, "Declared size must be positive.");
        Assert.Equal(expected.Message, error.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\u2003")]
    public void First_invalid_text_wins_even_when_size_is_invalid(string? invalid)
    {
        var valid = new Upload();
        var input = new Upload
        {
            OwnerType = invalid!,
            Original = invalid!,
            Sanitized = invalid!,
            ContentType = invalid!,
            Key = invalid!,
            Uploader = invalid!,
            Size = 0
        };

        Check("ownerType");
        input = input with { OwnerType = valid.OwnerType };
        Check("originalFileName");
        input = input with { Original = valid.Original };
        Check("sanitizedFileName");
        input = input with { Sanitized = valid.Sanitized };
        Check("contentType");
        input = input with { ContentType = valid.ContentType };
        Check("storageKey");
        input = input with { Key = valid.Key };
        Check("createdByUserId");
        AssertInvalidDeclaration(input with { Uploader = valid.Uploader });

        void Check(string parameter)
        {
            if (invalid is null)
                Assert.Throws<ArgumentNullException>(parameter, () => input.Open());
            else
                Assert.Throws<ArgumentException>(parameter, () => input.Open());
        }
    }

    [Fact]
    public void Caller_supplied_text_and_deadline_round_trip_exactly()
    {
        var request = new Upload
        {
            OwnerType = " Product ",
            OwnerId = Guid.Empty,
            Original = " صورة 1.png ",
            Sanitized = " photo-1.png\t",
            ContentType = " image/png ",
            Key = " tenants/t//product/p1/PHOTO-1.png ",
            Uploader = " user-1 ",
            Visibility = (Visibility)73,
            Deadline = new DateTimeOffset(2001, 2, 3, 4, 5, 6, TimeSpan.FromHours(4)).AddTicks(7)
        };
        var asset = request.Open();

        Assert.Equal(request.OwnerType, asset.OwnerType);
        Assert.Equal(request.OwnerId, asset.OwnerId);
        Assert.Equal(request.Original, asset.OriginalFileName);
        Assert.Equal(request.Sanitized, asset.FileName);
        Assert.Equal(request.ContentType, asset.ContentType);
        Assert.Equal(request.Key, asset.StorageKey);
        Assert.Equal(request.Uploader, asset.CreatedByUserId);
        Assert.Equal(request.Visibility, asset.Visibility);
        Assert.True(request.Deadline.EqualsExact(Assert.IsType<DateTimeOffset>(asset.UploadDeadline)));
    }

    [Fact]
    public void MarkAvailable_Should_TransitionToAvailable_When_ScanClean() =>
        Complete(new Upload().Open(), 2048, ScanStatus.Clean, FileAssetStatus.Available);

    [Fact]
    public void MarkAvailable_Should_TransitionToQuarantined_When_ScanInfected() =>
        Complete(new Upload().Open(), 2048, ScanStatus.Infected, FileAssetStatus.Quarantined);

    [Theory]
    [InlineData(1L, long.MaxValue)]
    [InlineData(long.MaxValue, 1L)]
    public void Declared_and_final_sizes_have_independent_positive_ranges(long declared, long actual)
    {
        var request = new Upload { Size = declared, OwnerId = null, Visibility = Visibility.Private };
        var asset = request.Open();
        Assert.Equal(declared, asset.SizeBytes);
        var first = Complete(asset, actual, ScanStatus.Clean, FileAssetStatus.Available);
        var second = Complete((request with { Id = Guid.NewGuid() }).Open(),
            actual, ScanStatus.Infected, FileAssetStatus.Quarantined);
        Assert.NotEqual(first.EventId, second.EventId);
    }

    private static FileFinalizedDomainEvent Complete(
        FileAsset asset, long size, ScanStatus outcome, FileAssetStatus expected)
    {
        var before = State.Read(asset);
        var start = DateTimeOffset.UtcNow;
        asset.MarkAvailable(size, outcome);
        var end = DateTimeOffset.UtcNow;

        var finalized = Assert.IsType<FileFinalizedDomainEvent>(Assert.Single(asset.DomainEvents));
        Assert.Equal(before.Id, finalized.FileAssetId);
        Assert.Equal(before.OwnerType, finalized.OwnerType);
        Assert.Equal(before.OwnerId, finalized.OwnerId);
        Assert.Equal(expected, finalized.FinalStatus);
        Assert.NotEqual(Guid.Empty, finalized.EventId);
        Assert.NotEqual(before.Id, finalized.EventId);
        Assert.Equal(TimeSpan.Zero, finalized.OccurredOnUtc.Offset);
        Assert.InRange(finalized.OccurredOnUtc, start, end);
        var after = before with
        {
            Status = expected,
            Scan = outcome,
            Size = size,
            Deadline = null,
            Updated = before.Revision(asset, start.UtcDateTime, end.UtcDateTime),
            Event = finalized
        };
        after.Check(asset);
        return finalized;
    }

    [Fact]
    public void MarkAvailable_Should_Reject_When_NotPendingUpload()
    {
        var asset = new Upload().Open();
        asset.MarkAvailable(2048, ScanStatus.Clean);
        AssertDuplicateRejected(asset, 4096, ScanStatus.Clean);
    }

    [Theory]
    [InlineData(ScanStatus.Clean)]
    [InlineData(ScanStatus.Infected)]
    public void Final_status_takes_precedence_over_bad_size_and_scan(ScanStatus result)
    {
        var asset = new Upload().Open();
        asset.MarkAvailable(2048, result);
        AssertDuplicateRejected(asset, 0, ScanStatus.ScanFailed);
        AssertDuplicateRejected(asset, 4096, ScanStatus.Infected);
    }

    [Fact]
    public void Draining_the_event_does_not_reopen_the_upload()
    {
        var asset = new Upload().Open();
        asset.MarkAvailable(2048, ScanStatus.Clean);
        asset.ClearDomainEvents();
        Assert.Empty(asset.DomainEvents);
        AssertDuplicateRejected(asset, 8192, ScanStatus.Infected);
        asset.ChangeVisibility(Visibility.Private);
        asset.RelocateStorage("private/" + ProductKey);
        Assert.Empty(asset.DomainEvents);
    }

    private static void AssertDuplicateRejected(FileAsset asset, long size, ScanStatus scan)
    {
        var before = State.Read(asset);
        var error = Assert.Throws<CustomException>(() => asset.MarkAvailable(size, scan));
        AssertConflict(error, before.Status, "Files.CannotFinalizeInStatus",
            $"Cannot finalize file in status {before.Status}.");
        before.Check(asset);
    }

    [Theory]
    [InlineData(long.MinValue, ScanStatus.Clean)]
    [InlineData(-1L, ScanStatus.Infected)]
    [InlineData(0L, ScanStatus.Clean)]
    [InlineData(0L, ScanStatus.ScanFailed)]
    public void Invalid_actual_size_is_rejected_before_examining_scan(long size, ScanStatus result)
    {
        var asset = new Upload().Open();
        var before = State.Read(asset);
        var error = Assert.Throws<ArgumentOutOfRangeException>(
            "actualSize", () => asset.MarkAvailable(size, result));
        var expected = new ArgumentOutOfRangeException(error.ParamName, "Actual size must be positive.");
        Assert.Equal(expected.Message, error.Message);
        before.Check(asset);
    }

    [Theory]
    [InlineData(ScanStatus.NotScanned)]
    [InlineData(ScanStatus.ScanFailed)]
    [InlineData((ScanStatus)(-1))]
    [InlineData((ScanStatus)71)]
    public void Unverified_upload_can_be_retried_without_partial_changes(ScanStatus outcome)
    {
        var asset = new Upload().Open();
        asset.RelocateStorage("private/" + asset.StorageKey);
        var before = State.Read(asset);
        var error = Assert.Throws<CustomException>(() => asset.MarkAvailable(512, outcome));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
        Assert.Equal("The protected upload could not be verified.", error.Message);
        Assert.Null(error.ResourceSource);
        Assert.Null(error.MessageKey);
        Assert.Empty(error.MessageArgs);
        before.Check(asset);
        Complete(asset, 768, ScanStatus.Clean, FileAssetStatus.Available);
    }

    [Theory]
    [InlineData(false, Visibility.Public)]
    [InlineData(false, Visibility.Private)]
    [InlineData(true, Visibility.Public)]
    [InlineData(true, Visibility.Private)]
    public void Visibility_requires_availability_even_for_the_same_value(bool quarantined, Visibility next)
    {
        var asset = new Upload().Open();
        if (quarantined)
            asset.MarkAvailable(2048, ScanStatus.Infected);
        var before = State.Read(asset);
        var error = Assert.Throws<CustomException>(() => asset.ChangeVisibility(next));
        AssertConflict(error, before.Status, "Files.CannotChangeVisibilityInStatus",
            $"Cannot change visibility while file is in status {before.Status}.");
        before.Check(asset);
    }

    private static void AssertConflict(
        CustomException error, FileAssetStatus status, string key, string message)
    {
        Assert.Equal(HttpStatusCode.Conflict, error.StatusCode);
        Assert.Equal(message, error.Message);
        Assert.Equal(typeof(FilesResources), error.ResourceSource);
        Assert.Equal(key, error.MessageKey);
        Assert.Equal(status, Assert.IsType<FileAssetStatus>(Assert.Single(error.MessageArgs)));
    }

    [Fact]
    public void Immediate_visibility_reversal_advances_revision_twice()
    {
        var asset = new Upload().Open();
        asset.MarkAvailable(2048, ScanStatus.Clean);
        var publicState = State.Read(asset);
        asset.ChangeVisibility(Visibility.Public);
        publicState.Check(asset);

        var restricted = publicState with { Visibility = Visibility.Private };
        restricted.CheckChange(asset, () => asset.ChangeVisibility(Visibility.Private));
        var restored = State.Read(asset) with { Visibility = Visibility.Public };
        restored.CheckChange(asset, () => asset.ChangeVisibility(Visibility.Public));
    }

    [Fact]
    public void Restore_Should_BeIdempotent_When_NotDeleted()
    {
        var asset = new Upload().Open();
        var before = State.Read(asset);
        asset.Restore();
        Assert.False(asset.IsDeleted);
        before.Check(asset);
    }

    [Fact]
    public void Restore_clears_both_deletion_markers_only_once()
    {
        var asset = new Upload().Open();
        asset.MarkAvailable(2048, ScanStatus.Infected);
        SetDeleted(asset);
        var restored = State.Read(asset) with { Deleted = false, DeletedOn = null, DeletedBy = null };
        restored.CheckChange(asset, asset.Restore);
        var live = State.Read(asset);
        asset.Restore();
        live.Check(asset);
    }

    [Fact]
    public void RelocateStorage_Should_PointTheAssetAtTheNewKey()
    {
        var asset = new Upload().Open();
        const string target = "public/" + ProductKey;
        var moved = State.Read(asset) with { Key = target };
        moved.CheckChange(asset, () => asset.RelocateStorage(target));
    }

    [Fact]
    public void RelocateStorage_Should_BeANoOp_When_TheKeyIsUnchanged()
    {
        var asset = new Upload().Open();
        var before = State.Read(asset);
        asset.RelocateStorage(new string(ProductKey.AsSpan()));
        Assert.Null(asset.UpdatedAtUtc);
        before.Check(asset);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void RelocateStorage_Should_RejectAnEmptyKey(string key)
    {
        var asset = new Upload().Open();
        var before = State.Read(asset);
        Assert.Throws<ArgumentException>("newStorageKey", () => asset.RelocateStorage(key));
        before.Check(asset);
    }

    [Theory]
    [InlineData(ScanStatus.Infected)]
    [InlineData(ScanStatus.Clean)]
    public void Finalized_files_can_move_by_ordinal_key_without_losing_the_event(ScanStatus result)
    {
        var asset = new Upload().Open();
        asset.MarkAvailable(2048, result);
        var initial = State.Read(asset);
        Assert.Throws<ArgumentNullException>("newStorageKey", () => asset.RelocateStorage(null!));
        initial.Check(asset);
        Assert.Throws<ArgumentException>("newStorageKey", () => asset.RelocateStorage("\t\u2003"));
        initial.Check(asset);
        foreach (var target in new[] { ProductKey.ToUpperInvariant(), " café ", " cafe\u0301 " })
        {
            var moved = State.Read(asset) with { Key = target };
            moved.CheckChange(asset, () => asset.RelocateStorage(target));
            var stable = State.Read(asset);
            asset.RelocateStorage(new string(target.AsSpan()));
            stable.Check(asset);
        }
    }

    [Theory]
    [InlineData(0, null, 10)]
    [InlineData(1, null, 20)]
    [InlineData(9, 30, 40)]
    [InlineData(21, 10, 40)]
    [InlineData(19, 21, 40)]
    public void A_backward_clock_still_leaves_one_microsecond_after_the_later_ceiling(
        int creationTicks, int? updateTicks, int expectedTicks)
    {
        var asset = new Upload().Open();
        var future = new DateTime(9900, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        SetPersisted(asset, nameof(FileAsset.CreatedAtUtc), future.AddTicks(creationTicks));
        if (updateTicks is int ticks)
            SetPersisted(asset, nameof(FileAsset.UpdatedAtUtc), future.AddTicks(ticks));

        asset.MarkAvailable(2048, ScanStatus.Clean);
        CheckTime(expectedTicks);
        asset.RelocateStorage("public/" + ProductKey);
        CheckTime(expectedTicks + 10);
        asset.ChangeVisibility(Visibility.Private);
        CheckTime(expectedTicks + 20);
        asset.ChangeVisibility(Visibility.Public);
        CheckTime(expectedTicks + 30);
        SetDeleted(asset);
        asset.Restore();
        CheckTime(expectedTicks + 40);
        Assert.Single(asset.DomainEvents);

        void CheckTime(int offset)
        {
            Assert.Equal(future.AddTicks(creationTicks), asset.CreatedAtUtc);
            Assert.Equal(future.AddTicks(offset), asset.UpdatedAtUtc);
            Assert.Equal(DateTimeKind.Utc, asset.UpdatedAtUtc!.Value.Kind);
        }
    }

    private static void SetDeleted(FileAsset asset)
    {
        SetPersisted(asset, nameof(FileAsset.IsDeleted), true);
        SetPersisted(asset, nameof(FileAsset.DeletedOnUtc), DateTimeOffset.UtcNow);
        SetPersisted(asset, nameof(FileAsset.DeletedBy), "user-2");
    }

    // Only model persisted deletion and timestamps that public commands cannot arrange.
    private static void SetPersisted(FileAsset asset, string property, object value) =>
        typeof(FileAsset).GetProperty(property)!.SetValue(asset, value);

    private sealed record State(
        Guid Id, string OwnerType, Guid? OwnerId, string Uploader, string Original, string FileName,
        string Key, string ContentType, long Size, Visibility Visibility, FileAssetStatus Status,
        ScanStatus Scan, DateTimeOffset? Deadline, DateTime Created, DateTime? Updated,
        bool Deleted, DateTimeOffset? DeletedOn, string? DeletedBy, FileFinalizedDomainEvent? Event)
    {
        public static State Read(FileAsset asset) => new(
            asset.Id, asset.OwnerType, asset.OwnerId, asset.CreatedByUserId, asset.OriginalFileName,
            asset.FileName, asset.StorageKey, asset.ContentType, asset.SizeBytes, asset.Visibility,
            asset.Status, asset.ScanStatus, asset.UploadDeadline, asset.CreatedAtUtc, asset.UpdatedAtUtc,
            asset.IsDeleted, asset.DeletedOnUtc, asset.DeletedBy, asset.DomainEvents.Count > 0
                ? Assert.IsType<FileFinalizedDomainEvent>(Assert.Single(asset.DomainEvents))
                : null);

        public void Check(FileAsset asset)
        {
            Assert.Equal(this, Read(asset));
            Assert.Equal(Created.Kind, asset.CreatedAtUtc.Kind);
            Assert.Equal(Updated?.Kind, asset.UpdatedAtUtc?.Kind);
            Assert.Equal(Deadline?.Offset, asset.UploadDeadline?.Offset);
            Assert.Equal(DeletedOn?.Offset, asset.DeletedOnUtc?.Offset);
            if (Event is not null)
                Assert.Same(Event, Assert.Single(asset.DomainEvents));
        }

        public void CheckChange(FileAsset asset, Action change)
        {
            var start = DateTime.UtcNow;
            change();
            var expected = this with { Updated = Revision(asset, start, DateTime.UtcNow) };
            expected.Check(asset);
        }

        public DateTime Revision(FileAsset asset, DateTime start, DateTime end)
        {
            const long unit = TimeSpan.TicksPerMicrosecond;
            var prior = Math.Max(Created.Ticks, Updated?.Ticks ?? 0);
            var minimum = ((prior + unit - 1) / unit + 1) * unit;
            var update = Assert.IsType<DateTime>(asset.UpdatedAtUtc);
            Assert.Equal(DateTimeKind.Utc, update.Kind);
            Assert.Equal(0L, update.Ticks % unit);
            Assert.InRange(update.Ticks,
                Math.Max(minimum, start.Ticks / unit * unit),
                Math.Max(minimum, end.Ticks / unit * unit));
            return update;
        }
    }
}
