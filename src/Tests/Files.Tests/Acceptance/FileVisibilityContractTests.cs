using System.Net;
using Files.Tests.Services;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Features.v1.ChangeVisibility;
using GhaylStack.Modules.Files.Localization;
using GhaylStack.Modules.Files.Services;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using static Files.Tests.Services.RelocationFixture;

namespace Files.Tests.Acceptance;

public sealed class FileVisibilityContractTests
{
    private const string Missing = "Files.FileNotFound";
    private const string Denied = "Files.NotAllowedToChangeVisibility";

    [Fact]
    public async Task InputErrorsPrecedeTheCallerAndStorageInContractOrder()
    {
        using var store = new RelocationFixture();
        await using var db = store.Open();
        var access = new Access();
        var handler = access.Handler(store, db);
        var cancelled = new CancellationToken(true);
        var invalid = new ChangeFileVisibilityCommand(store.Id, (Visibility)71);

        await Assert.ThrowsAsync<ArgumentNullException>("cmd",
            async () => await handler.Handle(null!, cancelled).ConfigureAwait(true));
        var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await handler.Handle(invalid, cancelled).ConfigureAwait(true));
        Assert.Equal(cancelled, cancellation.CancellationToken);
        var error = await Assert.ThrowsAsync<CustomException>(
            async () => await handler.Handle(invalid, Token).ConfigureAwait(true));
        Check(error, HttpStatusCode.BadRequest, "Files.UnknownVisibility");
        Assert.Equal("Unknown visibility value '71'.", error.Message);
        Assert.Equal(invalid.Visibility, Assert.IsType<Visibility>(Assert.Single(error.MessageArgs)));
        Assert.Empty(access.User.ReceivedCalls());
        Assert.Empty(access.Decisions);
        store.AssertIdle();
    }

    [Theory]
    [InlineData("anonymous")]
    [InlineData("empty actor")]
    [InlineData("tenant case")]
    [InlineData("foreign row")]
    [InlineData("absent")]
    [InlineData("deleted flag")]
    [InlineData("deleted timestamp")]
    [InlineData("relocator tenant")]
    public async Task CallerAndRowScopeFailuresShareOneMissingFileResponse(string reason)
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var access = new Access();
        if (reason != "absent")
            await store.SeedAsync(reason == "foreign row" ? OtherTenant : Tenant, deleted: reason == "deleted flag");
        if (reason == "deleted timestamp")
        {
            await using var seed = store.Open();
            var row = await seed.FileAssets.SingleAsync(Token);
            seed.Entry(row).Property(file => file.DeletedOnUtc).CurrentValue = store.Clock.Origin;
            await seed.SaveChangesAsync(Token);
        }

        if (reason == "anonymous")
            access.User.IsAuthenticated().Returns(false);
        if (reason == "empty actor")
            access.User.GetUserId().Returns(Guid.Empty);
        if (reason == "tenant case")
            access.User.GetTenant().Returns("RELOCATION");
        await using var db = store.Open();
        var relocation = reason == "relocator tenant" ? store.Create(db, selection: Accessor(OtherTenant)) : null;
        var handler = access.Handler(store, db, relocation);

        var error = await Assert.ThrowsAsync<NotFoundException>(() =>
            handler.Handle(new(store.Id, Visibility.Public), Token).AsTask());

        Check(error, HttpStatusCode.NotFound, Missing);
        Assert.Equal("file not found", error.Message);
        Assert.Empty(error.MessageArgs);
        if (reason == "relocator tenant")
            Assert.Single(access.Decisions);
        else
            Assert.Empty(access.Decisions);
        Assert.Empty(db.ChangeTracker.Entries());
        store.AssertIdle();
    }

    [Theory]
    [InlineData("unregistered", "Files.NoAccessPolicy")]
    [InlineData("rejected", Denied)]
    [InlineData("private only", Denied)]
    [InlineData("source held", Denied)]
    [InlineData("destination held", Denied)]
    public async Task NeitherPermissionNorPlacementCanBeInferredFromAnOtherwiseValidFile(string reason, string key)
    {
        using var store = new RelocationFixture();
        var before = await store.PrepareAsync();
        if (reason is "source held" or "destination held")
            await store.SeedAsync(key: reason == "source held" ? store.OldKey : store.NewKey,
                id: Guid.NewGuid(), deleted: true);
        var access = new Access
        {
            OwnerType = reason == "unregistered" ? "Ticket" : "myFILES",
            RequiresPrivateFiles = reason == "private only",
            Decide = _ => Task.FromResult(reason != "rejected")
        };
        await using var db = store.Open();
        var handler = access.Handler(store, db);

        var error = await Assert.ThrowsAsync<ForbiddenException>(() =>
            handler.Handle(new(store.Id, Visibility.Public), Token).AsTask());

        Check(error, HttpStatusCode.Forbidden, key);
        Assert.Empty(error.MessageArgs);
        if (reason == "unregistered")
            Assert.Empty(access.Decisions);
        else
            access.AssertDecision(before, Token);
        SameRow(before, await store.ReadAsync());
        store.AssertIdle();
    }

    [Theory]
    [InlineData("tenant")]
    [InlineData("owner")]
    [InlineData("id")]
    [InlineData("filename")]
    [InlineData("unmanaged")]
    [InlineData("private owner")]
    [InlineData("scan")]
    [InlineData("size")]
    [InlineData("media")]
    public async Task PublicAdmissionRejectsMismatchedOrIneligibleMetadataBeforeTransfer(string reason)
    {
        using var store = new RelocationFixture();
        var key = reason switch
        {
            "tenant" => store.Key(OtherTenant, Visibility.Private),
            "id" => StorageKeyBuilder.Build(Tenant, "MyFiles", Guid.NewGuid(), Leaf, store.Clock.Origin, Visibility.Private),
            "filename" => StorageKeyBuilder.Build(Tenant, "MyFiles", store.Id, "other.pdf", store.Clock.Origin, Visibility.Private),
            "owner" or "private owner" => StorageKeyBuilder.Build(Tenant, "Ticket", store.Id, Leaf,
                store.Clock.Origin, Visibility.Private),
            "unmanaged" => "uploads/manual.pdf",
            _ => store.OldKey
        };
        var before = await store.PrepareAsync(key);
        var access = new Access();
        await using (var seed = store.Open())
        {
            var entry = seed.Entry(await seed.FileAssets.SingleAsync(Token));
            if (reason == "private owner")
            {
                access.OwnerType = "Ticket";
                entry.Property(file => file.OwnerType).CurrentValue = access.OwnerType;
            }
            if (reason == "scan")
                entry.Property(file => file.ScanStatus).CurrentValue = ScanStatus.NotScanned;
            if (reason == "size")
                entry.Property(file => file.SizeBytes).CurrentValue = 0;
            if (reason == "media")
                entry.Property(file => file.ContentType).CurrentValue = "image/png";
            await seed.SaveChangesAsync(Token);
        }
        await using var db = store.Open();
        var handler = access.Handler(store, db);

        var error = await Assert.ThrowsAsync<ForbiddenException>(() =>
            handler.Handle(new(before.Id, Visibility.Public), Token).AsTask());

        Check(error, HttpStatusCode.Forbidden, Denied);
        Assert.Single(access.Decisions);
        var stored = Assert.IsType<FileAsset>(await store.ReadAsync());
        Assert.Equal(Visibility.Private, stored.Visibility);
        SameKey(key, stored.StorageKey);
        store.AssertIdle();
    }

    [Theory]
    [InlineData(false, FileAssetStatus.PendingUpload)]
    [InlineData(true, FileAssetStatus.Quarantined)]
    public async Task AuthorizedUnavailableRowsKeepTheDomainConflictEvenWithAnUnplacedKey(
        bool quarantined, FileAssetStatus expected)
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var before = FileAsset.CreatePending(store.Id, "MyFiles", Guid.NewGuid(), "Original.pdf", Leaf,
            MediaType, Body.Length, "unplaced", Visibility.Private, "fixture-uploader", store.Clock.Origin.AddHours(1));
        if (quarantined)
            before.MarkAvailable(Body.Length, ScanStatus.Infected);
        await using (var seed = store.Open())
        {
            seed.FileAssets.Add(before);
            await seed.SaveChangesAsync(Token);
        }

        var access = new Access();
        await using var db = store.Open();
        var handler = access.Handler(store, db);

        var error = await Assert.ThrowsAsync<CustomException>(() =>
            handler.Handle(new(store.Id, Visibility.Public), Token).AsTask());

        Check(error, HttpStatusCode.Conflict, "Files.CannotChangeVisibilityInStatus");
        Assert.Equal(expected, Assert.IsType<FileAssetStatus>(Assert.Single(error.MessageArgs)));
        access.AssertDecision(before, Token);
        SameRow(before, await store.ReadAsync());
        store.AssertIdle();
    }

    [Theory]
    [InlineData(Visibility.Private, Visibility.Public)]
    [InlineData(Visibility.Public, Visibility.Private)]
    public async Task OneAuthorizedMoveProjectsTheDurablePlacementAndItsExactMetadata(Visibility from, Visibility to)
    {
        using var store = new RelocationFixture();
        var before = await store.PrepareAsync(visibility: from);
        var access = new Access { RequiresPrivateFiles = to == Visibility.Private };
        await using var db = store.Open();
        var handler = access.Handler(store, db);
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var result = await handler.Handle(new(store.Id, to), scope.Token);

        access.AssertDecision(before, scope.Token);
        var committed = Assert.IsType<FileAsset>(await store.ReadAsync());
        AssertAdvanced(before, committed);
        Assert.Equal(to, committed.Visibility);
        SameKey(store.Key(Tenant, to), committed.StorageKey);
        var change = store.AssertEvent(before, committed);
        Assert.Equal(change.NewPublicUrl, result.PublicUrl);
        Assert.Equal(committed.Id, result.Id);
        Assert.Equal(committed.OwnerType, result.OwnerType);
        Assert.Equal(committed.OwnerId, result.OwnerId);
        Assert.Equal(committed.OriginalFileName, result.OriginalFileName);
        Assert.Equal(committed.CreatedByUserId, result.CreatedByUserId);
        Assert.Equal(committed.ContentType, result.ContentType);
        Assert.Equal(committed.SizeBytes, result.SizeBytes);
        Assert.Equal(committed.Visibility, result.Visibility);
        Assert.Equal(committed.Status, result.Status);
        Assert.Equal((int)committed.ScanStatus, result.ScanStatus);
        Assert.Equal(committed.CreatedAtUtc, result.CreatedAtUtc);
        store.Storage.HasBytes(committed.StorageKey);
        store.Storage.Absent(before.StorageKey);
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Null(db.Database.CurrentTransaction);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EqualVisibilityStillRequiresAuthorizationAndRepairsHistoricalPlacement(bool historical)
    {
        using var store = new RelocationFixture();
        var before = await store.PrepareAsync(historical ? store.HistoricalKey : store.OldKey);
        await using var db = store.Open();
        var access = new Access();
        var handler = access.Handler(store, db);

        var result = await handler.Handle(new(store.Id, Visibility.Private), Token);

        access.AssertDecision(before, Token);
        Assert.Null(result.PublicUrl);
        Assert.Equal(Visibility.Private, result.Visibility);
        var committed = Assert.IsType<FileAsset>(await store.ReadAsync());
        if (historical)
        {
            AssertAdvanced(before, committed);
            Assert.True(StorageKeyBuilder.IsUnderVisibilityRoot(committed.StorageKey, Visibility.Private));
            store.AssertEvent(before, committed);
            store.Storage.HasBytes(committed.StorageKey);
            store.Storage.HasBytes(before.StorageKey);
        }
        else
        {
            SameRow(before, committed);
            store.AssertIdle();
        }
    }

    [Theory]
    [InlineData("revision", false)]
    [InlineData("status", false)]
    [InlineData("scan", false)]
    [InlineData("policy", false)]
    [InlineData("deleted", true)]
    [InlineData("actor", true)]
    public async Task PermissionCannotOutliveItsCallerPolicyOrFileVersion(string drift, bool hidden)
    {
        using var store = new RelocationFixture();
        var before = await store.PrepareAsync();
        await using var db = store.Open();
        var access = new Access();
        access.Decide = async token =>
        {
            Assert.Empty(db.ChangeTracker.Entries());
            using var writer = store.Open();
            var entry = writer.Entry(await writer.FileAssets.SingleAsync(token).ConfigureAwait(true));
            switch (drift)
            {
                case "revision":
                    entry.Property(file => file.OriginalFileName).CurrentValue = "edited.pdf";
                    break;
                case "status":
                    entry.Property(file => file.Status).CurrentValue = FileAssetStatus.Quarantined;
                    break;
                case "scan":
                    entry.Property(file => file.ScanStatus).CurrentValue = ScanStatus.ScanFailed;
                    break;
                case "deleted":
                    entry.Property(file => file.IsDeleted).CurrentValue = true;
                    break;
                case "actor":
                    access.User.GetUserId().Returns(Guid.NewGuid());
                    break;
                case "policy":
                    access.OwnerType = "User";
                    break;
                default:
                    throw new InvalidOperationException("Unexpected policy scenario.");
            }
            await writer.SaveChangesAsync(token).ConfigureAwait(true);
            return true;
        };
        var handler = access.Handler(store, db);

        var error = await Assert.ThrowsAnyAsync<CustomException>(() =>
            handler.Handle(new(store.Id, Visibility.Public), Token).AsTask());

        if (hidden)
            Check(Assert.IsType<NotFoundException>(error), HttpStatusCode.NotFound, Missing);
        else
            Check(Assert.IsType<ForbiddenException>(error), HttpStatusCode.Forbidden, Denied);
        access.AssertDecision(before, Token);
        store.AssertIdle();
        Assert.Null(db.Database.CurrentTransaction);
        Assert.Empty(db.ChangeTracker.Entries());
        if (drift == "deleted")
            Assert.Null(await store.ReadAsync());
        else
        {
            var stored = Assert.IsType<FileAsset>(await store.ReadAsync());
            Assert.Equal(before.Visibility, stored.Visibility);
            SameKey(before.StorageKey, stored.StorageKey);
            if (drift == "revision")
                Assert.Equal("edited.pdf", stored.OriginalFileName);
        }
    }

    [Fact]
    public async Task UncommittedLocalEditsStayWithTheCallerAndCannotSupplyOwnerData()
    {
        using var store = new RelocationFixture();
        var before = await store.PrepareAsync();
        await using var db = store.Open();
        var local = await db.FileAssets.SingleAsync(Token);
        db.Entry(local).Property(file => file.CreatedByUserId).CurrentValue = "pending-uploader";
        var access = new Access();
        var handler = access.Handler(store, db);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.Handle(new(store.Id, Visibility.Public), Token).AsTask());

        Assert.Equal("The file operation requires a context without pending changes.", error.Message);
        access.AssertDecision(before, Token);
        Assert.Equal(EntityState.Modified, db.Entry(local).State);
        Assert.Equal("pending-uploader", local.CreatedByUserId);
        var stored = Assert.IsType<FileAsset>(await store.ReadAsync());
        Assert.Equal(before.CreatedByUserId, stored.CreatedByUserId);
        SameRow(before, stored);
        store.AssertIdle();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RevocationDuringTransferRollsBackAndDetachesTheRequestGuard(bool actorChanged)
    {
        using var store = new RelocationFixture();
        var before = await store.PrepareAsync();
        await using var db = store.Open();
        var access = new Access();
        var handler = access.Handler(store, db);
        store.Storage.AfterCreate = key =>
        {
            SameKey(store.NewKey, key);
            if (actorChanged)
                access.User.GetUserId().Returns(Guid.NewGuid());
            else
                access.RequiresPrivateFiles = true;
            return Task.CompletedTask;
        };

        var error = await Assert.ThrowsAnyAsync<CustomException>(() =>
            handler.Handle(new(store.Id, Visibility.Public), Token).AsTask());

        if (actorChanged)
            Check(Assert.IsType<NotFoundException>(error), HttpStatusCode.NotFound, Missing);
        else
            Check(Assert.IsType<ForbiddenException>(error), HttpStatusCode.Forbidden, Denied);
        access.AssertDecision(before, Token);
        SameRow(before, await store.ReadAsync());
        store.Storage.HasBytes(store.OldKey);
        store.Storage.Absent(store.NewKey);
        SameKey(store.NewKey, Assert.Single(store.Storage.Retirements));
        Assert.Empty(store.Writer.Attempts);
        Assert.Null(db.Database.CurrentTransaction);
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Equal(0, await db.SaveChangesAsync(Token));
    }

    [Fact]
    public async Task CallerDriftAfterTheSaveWithholdsTheResponseWithoutUndoingTheCommittedMove()
    {
        using var store = new RelocationFixture();
        var before = await store.PrepareAsync();
        await using var db = store.Open();
        var access = new Access();
        var handler = access.Handler(store, db);
        db.SavedChanges += (_, _) => access.User.GetTenant().Returns(OtherTenant);

        var error = await Assert.ThrowsAsync<NotFoundException>(() =>
            handler.Handle(new(store.Id, Visibility.Public), Token).AsTask());

        Check(error, HttpStatusCode.NotFound, Missing);
        var committed = Assert.IsType<FileAsset>(await store.ReadAsync());
        Assert.Equal(Visibility.Public, committed.Visibility);
        SameKey(store.NewKey, committed.StorageKey);
        store.AssertEvent(before, committed);
        store.Storage.HasBytes(store.NewKey);
        store.Storage.Absent(store.OldKey);
        Assert.Equal(0, await db.SaveChangesAsync(Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PolicyCancellationAndFailureNeverReachStorage(bool cancel)
    {
        using var store = new RelocationFixture();
        var before = await store.PrepareAsync();
        await using var db = store.Open();
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var failure = new IOException("Owner lookup unavailable.");
        var access = new Access();
        access.Decide = async token =>
        {
            if (cancel)
            {
                await scope.CancelAsync().ConfigureAwait(true);
                token.ThrowIfCancellationRequested();
            }
            throw failure;
        };
        var handler = access.Handler(store, db);

        var error = await Record.ExceptionAsync(() => handler.Handle(new(store.Id, Visibility.Public), scope.Token).AsTask());

        if (cancel)
            Assert.Equal(scope.Token, Assert.IsAssignableFrom<OperationCanceledException>(error).CancellationToken);
        else
            Assert.Same(failure, error);
        access.AssertDecision(before, scope.Token);
        SameRow(before, await store.ReadAsync());
        store.AssertIdle();
    }

    private static void Check(CustomException error, HttpStatusCode status, string key)
    {
        Assert.Equal(status, error.StatusCode);
        Assert.Equal(key, error.MessageKey);
        Assert.Equal(typeof(FilesResources), error.ResourceSource);
        Assert.Empty(error.ErrorMessages);
    }

    private sealed class Access : IFileAccessPolicy
    {
        private readonly Guid _actor = Guid.NewGuid();
        internal ICurrentUser User { get; } = Substitute.For<ICurrentUser>();
        internal List<(FileAccessContext Context, string Actor, CancellationToken Token)> Decisions { get; } = [];
        internal Func<CancellationToken, Task<bool>> Decide { get; set; } = _ => Task.FromResult(true);
        public string OwnerType { get; set; } = "myFILES";
        public bool RequiresPrivateFiles { get; set; }

        internal Access()
        {
            User.IsAuthenticated().Returns(true);
            User.GetTenant().Returns(Tenant);
            User.GetUserId().Returns(_actor);
            User.ClearReceivedCalls();
        }

        internal ChangeFileVisibilityCommandHandler Handler(RelocationFixture store, FilesDbContext db,
            FileStorageRelocator? relocation = null) =>
            new(db, new FileAccessPolicyRegistry([this]), User, store.Storage, relocation ?? store.Create(db));

        internal void AssertDecision(FileAsset original, CancellationToken token)
        {
            var call = Assert.Single(Decisions);
            Assert.Equal(_actor.ToString("D"), call.Actor);
            Assert.Equal(token, call.Token);
            Assert.Equal(new FileAccessContext(original.Id, original.OwnerType, original.OwnerId,
                original.CreatedByUserId, (int)original.Visibility), call.Context);
        }

        public Task<bool> CanChangeVisibilityAsync(
            FileAccessContext context, string currentUserId, CancellationToken cancellationToken)
        {
            Decisions.Add((context, currentUserId, cancellationToken));
            return Decide(cancellationToken);
        }

        public Task<bool> CanAttachAsync(Guid? ownerId, string currentUserId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Unexpected attach decision.");

        public Task<bool> CanReadAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Unexpected read decision.");

        public Task<bool> CanDeleteAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Unexpected delete decision.");
    }
}
