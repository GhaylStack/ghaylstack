using System.Data.Common;
using Files.Tests.Services;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Features.v1.RestoreFile;
using GhaylStack.Modules.Files.Localization;
using GhaylStack.Modules.Files.Services;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;
using Xunit;

namespace Files.Tests.Acceptance;

public sealed class RestoreFileContractTests
{
    private const string Tenant = "acme";
    private const string OtherTenant = "globex";
    private static CancellationToken TestToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NullCommandTakesPrecedenceOverCancellation()
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var probe = new Probe();
        using var db = store.Open(Tenant, probe);
        var access = new Access();
        var handler = new RestoreFileCommandHandler(db, access.Registry, access.Caller);
        var error = await Assert.ThrowsAsync<ArgumentNullException>(
            () => handler.Handle(null!, new CancellationToken(true)).AsTask());

        Assert.Equal("cmd", error.ParamName);
        Assert.Empty(probe.Reads);
        Assert.Empty(probe.Saves);
        Assert.Empty(db.ChangeTracker.Entries());
        access.NoInteraction();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForeignAndUnknownKeysAreIndistinguishableEvenWithALocalDecoy(bool deleted)
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var foreign = await Seed(store, deleted, tenant: OtherTenant);
        var decoy = await Seed(store, deleted: true);
        var access = new Access();

        foreach (var key in new[] { foreign.Id, Guid.NewGuid(), Guid.Empty })
        {
            var probe = new Probe();
            using var db = store.Open(Tenant, probe);
            var handler = new RestoreFileCommandHandler(db, access.Registry, access.Caller);
            var error = await Assert.ThrowsAsync<NotFoundException>(
                () => handler.Handle(new(key), TestToken).AsTask());

            CheckMissing(error);
            probe.Check(key, saves: 0, TestToken);
            Assert.Empty(db.ChangeTracker.Entries<FileAsset>());
            access.NoInteraction();
        }

        await Verify(store, foreign, restored: false, tenant: OtherTenant);
        await Verify(store, decoy, restored: false);
    }

    [Fact]
    public async Task ATrackedKeyWithoutAStoredRowStillRequiresAScopedLookup()
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var access = new Access();
        var probe = new Probe();
        using var db = store.Open(Tenant, probe);
        var absent = Sample();
        db.FileAssets.Attach(absent);
        var handler = new RestoreFileCommandHandler(db, access.Registry, access.Caller);

        var error = await Assert.ThrowsAsync<NotFoundException>(
            () => handler.Handle(new(absent.Id), TestToken).AsTask());

        CheckMissing(error);
        probe.Check(absent.Id, saves: 0, TestToken);
        access.NoInteraction();
        Assert.Same(absent, Assert.Single(db.FileAssets.Local));
        Assert.Equal(EntityState.Unchanged, db.Entry(absent).State);
    }

    [Fact]
    public async Task RevisionAdvancesAtMicrosecondPrecisionEvenWhenThePriorClockWasAhead()
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var prior = DateTime.UtcNow.Date.AddDays(1);
        var before = await Seed(store, deleted: true, previousRevision: prior);
        Assert.Equal(prior, before.Asset.UpdatedAtUtc);
        var probe = new Probe();
        using var db = store.Open(Tenant, probe);
        var handler = new RestoreFileCommandHandler(db);

        Assert.Equal(Unit.Value, await handler.Handle(new(before.Id), TestToken));

        probe.Check(before.Id, saves: 1, TestToken);
        CheckTracked(db, before, restored: true);
        var after = await Verify(store, before, restored: true);
        Assert.True(after.Asset.UpdatedAtUtc >= prior.AddMicroseconds(1));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task PrivateOwnerRequiresPermissionEvenForLivePublicFiles(bool deleted, bool? permitted)
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var owner = Guid.NewGuid();
        var before = await Seed(store, deleted, ownerId: owner, staleMarkers: !deleted);
        var access = new Access(allow: permitted == true);
        var probe = new Probe();
        using var db = store.Open(Tenant, probe);
        var handler = new RestoreFileCommandHandler(db, access.Registry, permitted.HasValue ? access.Caller : null);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestToken);

        if (permitted == true)
        {
            Assert.Equal(Unit.Value, await handler.Handle(new(before.Id), source.Token));
        }
        else
        {
            var error = await Assert.ThrowsAsync<ForbiddenException>(
                () => handler.Handle(new(before.Id), source.Token).AsTask());
            CheckForbidden(error);
        }

        if (permitted.HasValue)
            access.OneDecision(owner, source.Token);
        else
            access.NoDecision();

        var restored = deleted && permitted == true;
        probe.Check(before.Id, saves: restored ? 1 : 0, source.Token);
        CheckTracked(db, before, restored);
        await Verify(store, before, restored);
    }

    [Theory]
    [InlineData(false, "omitted")]
    [InlineData(true, "omitted")]
    [InlineData(false, "null")]
    [InlineData(true, "null")]
    [InlineData(false, "empty")]
    [InlineData(true, "empty")]
    [InlineData(false, "unknown")]
    [InlineData(true, "unknown")]
    [InlineData(false, "ordinary")]
    [InlineData(true, "ordinary")]
    public async Task PrivateVisibilityAloneDoesNotRequireOwnerPermission(bool deleted, string registration)
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var before = await Seed(store, deleted, visibility: Visibility.Private, staleMarkers: !deleted);
        var access = new Access(
            policyOwner: registration == "unknown" ? "Other" : "Ticket",
            isPrivate: registration != "ordinary", allow: false);
        var probe = new Probe();
        using var db = store.Open(Tenant, probe);
        var unrelated = Sample();
        if (!deleted)
            db.FileAssets.Add(unrelated);

        var handler = registration switch
        {
            "omitted" => new RestoreFileCommandHandler(db),
            "null" => new RestoreFileCommandHandler(db, null, access.Caller),
            "empty" => new RestoreFileCommandHandler(db, new FileAccessPolicyRegistry([]), access.Caller),
            _ => new RestoreFileCommandHandler(db, access.Registry, access.Caller)
        };

        Assert.Equal(Unit.Value, await handler.Handle(new(before.Id), TestToken));
        probe.Check(before.Id, saves: deleted ? 1 : 0, TestToken);
        access.NoDecision();
        CheckState(db, before, db.FileAssets.Local.Single(x => x.Id == before.Id), deleted);
        await Verify(store, before, restored: deleted);
        if (!deleted)
        {
            Assert.Equal(EntityState.Added, db.Entry(unrelated).State);
            using var verification = store.Open(Tenant);
            Assert.False(await verification.FileAssets.AnyAsync(x => x.Id == unrelated.Id, TestToken));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuplicateOrdinaryRegistrationCannotWeakenTheRequiredPolicy(bool strictLast)
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var before = await Seed(store, deleted: true);
        var strict = new Access(allow: false);
        var ordinary = new Access(policyOwner: "TICKET", isPrivate: false);
        IFileAccessPolicy[] policies = strictLast
            ? [ordinary.Policy, strict.Policy]
            : [strict.Policy, ordinary.Policy];
        var registry = new FileAccessPolicyRegistry(policies);
        var probe = new Probe();
        using var db = store.Open(Tenant, probe);
        var handler = new RestoreFileCommandHandler(db, registry, strict.Caller);

        var error = await Assert.ThrowsAsync<ForbiddenException>(
            () => handler.Handle(new(before.Id), TestToken).AsTask());

        CheckForbidden(error);
        probe.Check(before.Id, saves: 0, TestToken);
        strict.OneDecision(null, TestToken);
        ordinary.NoDecision();
        CheckTracked(db, before, restored: false);
        await Verify(store, before, restored: false);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ScanStatus.Clean)]
    [InlineData(ScanStatus.Infected)]
    public async Task RecoveryClearsMarkersOncePreservingMetadataAndRechecksAccess(ScanStatus? scan)
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var before = await Seed(store, deleted: true, scan: scan);
        var decoy = await Seed(store, deleted: true);

        var recovered = await RunAuthorizedPass(store, before, restored: true);
        await RunAuthorizedPass(store, recovered, restored: false);
        await Verify(store, decoy, restored: false);
    }

    private static async Task<Snapshot> RunAuthorizedPass(RelocationFixture store, Snapshot before, bool restored)
    {
        var access = new Access(actor: Guid.Empty);
        var probe = new Probe { ReportZeroWritten = true };
        using var db = store.Open(Tenant, probe);
        var handler = new RestoreFileCommandHandler(db, access.Registry, access.Caller);

        var result = await handler.Handle(new(before.Id), TestToken).ConfigureAwait(true);
        Assert.Equal(Unit.Value, result);
        access.OneDecision(null, TestToken);
        probe.Check(before.Id, saves: restored ? 1 : 0, TestToken);
        CheckTracked(db, before, restored);
        return await Verify(store, before, restored).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SuspendedDecisionPrecedesMutationAndCanBeCanceled(bool cancel)
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var before = await Seed(store, deleted: true);
        var access = new Access();
        var probe = new Probe();
        using var db = store.Open(Tenant, probe);
        var handler = new RestoreFileCommandHandler(db, access.Registry, access.Caller);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestToken);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        access.Policy.Decide = token =>
        {
            entered.SetResult();
            return release.Task.WaitAsync(token);
        };

        var pending = handler.Handle(new(before.Id), source.Token).AsTask();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestToken);
            Assert.False(pending.IsCompleted);
            Assert.Empty(probe.Saves);
            CheckTracked(db, before, restored: false);
            if (cancel)
            {
                await source.CancelAsync();
                var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => pending.WaitAsync(TimeSpan.FromSeconds(10), TestToken));
                Assert.Equal(source.Token, error.CancellationToken);
            }
        }
        finally
        {
            release.TrySetResult(true);
        }

        if (!cancel)
            Assert.Equal(Unit.Value, await pending.ConfigureAwait(true));

        access.OneDecision(null, source.Token);
        probe.Check(before.Id, saves: cancel ? 0 : 1, source.Token);
        CheckTracked(db, before, restored: !cancel);
        await Verify(store, before, restored: !cancel);
    }

    [Fact]
    public async Task CanceledLookupNeverReachesOwnerOrSave()
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var before = await Seed(store, deleted: true);
        var access = new Access();
        var probe = new Probe();
        using var db = store.Open(Tenant, probe);
        var handler = new RestoreFileCommandHandler(db, access.Registry, access.Caller);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestToken);
        await source.CancelAsync();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => handler.Handle(new(before.Id), source.Token).AsTask());

        Assert.Equal(source.Token, error.CancellationToken);
        if (probe.Reads.Count != 0)
            probe.Check(before.Id, saves: 0, source.Token);
        Assert.Empty(probe.Saves);
        Assert.Empty(db.ChangeTracker.Entries());
        access.NoInteraction();
        await Verify(store, before, restored: false);
    }

    [Theory]
    [InlineData("query")]
    [InlineData("identity")]
    [InlineData("decision")]
    [InlineData("save")]
    public async Task FaultsPropagateWithoutRetryOrDurableChanges(string stage)
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var before = await Seed(store, deleted: true);
        var access = new Access();
        var fault = new InvalidOperationException(stage);
        var probe = new Probe
        {
            QueryFailure = stage == "query" ? fault : null,
            SaveFailure = stage == "save" ? fault : null
        };
        if (stage == "identity")
            access.Caller.GetUserId().Returns(_ => throw fault);
        if (stage == "decision")
            access.Policy.Decide = _ => Task.FromException<bool>(fault);

        using var db = store.Open(Tenant, probe);
        var handler = new RestoreFileCommandHandler(db, access.Registry, access.Caller);
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.Handle(new(before.Id), TestToken).AsTask());

        Assert.Same(fault, actual);
        probe.Check(before.Id, saves: stage == "save" ? 1 : 0, TestToken);
        if (stage == "query")
        {
            access.NoInteraction();
            Assert.Empty(db.ChangeTracker.Entries<FileAsset>());
        }
        else if (stage == "identity")
        {
            access.Caller.Received(1).GetUserId();
            access.NoPolicyDecision();
        }
        else
        {
            access.OneDecision(null, TestToken);
        }
        if (stage is "identity" or "decision")
            CheckTracked(db, before, restored: false);
        await Verify(store, before, restored: false);
    }

    [Fact]
    public async Task StorageKeyCollisionLeavesOriginalTombstoneDurable()
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var key = $"objects/{Guid.NewGuid():N}";
        var before = await Seed(store, deleted: true, key: key);
        var live = await Seed(store, deleted: false, key: key);
        var probe = new Probe();
        using var db = store.Open(Tenant, probe);
        var handler = new RestoreFileCommandHandler(db);

        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => handler.Handle(new(before.Id), TestToken).AsTask());

        var sqlite = Assert.IsType<Microsoft.Data.Sqlite.SqliteException>(error.InnerException);
        Assert.Equal(2067, sqlite.SqliteExtendedErrorCode); // SQLITE_CONSTRAINT_UNIQUE
        probe.Check(before.Id, saves: 1, TestToken);
        await Verify(store, before, restored: false);
        await Verify(store, live, restored: false);
    }

    [Fact]
    public async Task CallerRetainsTransactionOwnership()
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        var before = await Seed(store, deleted: true);
        var probe = new Probe();
        using (var db = store.Open(Tenant, probe))
        {
            using var transaction = await db.Database.BeginTransactionAsync(TestToken).ConfigureAwait(true);
            var handler = new RestoreFileCommandHandler(db);

            Assert.Equal(Unit.Value, await handler.Handle(new(before.Id), TestToken));
            probe.Check(before.Id, saves: 1, TestToken);
            CheckTracked(db, before, restored: true);
            Assert.Same(transaction, db.Database.CurrentTransaction);
            await transaction.RollbackAsync(TestToken);
        }

        await Verify(store, before, restored: false);
    }

    private static void CheckMissing(NotFoundException error)
    {
        Assert.Equal("file not found", error.Message);
        Assert.Equal(404, (int)error.StatusCode);
        Assert.Equal("Files.FileNotFound", error.MessageKey);
        Assert.Equal(typeof(FilesResources), error.ResourceSource);
        Assert.Empty(error.MessageArgs);
        Assert.Empty(error.ErrorMessages);
    }

    private static void CheckForbidden(ForbiddenException error)
    {
        Assert.Equal("Unauthorized access.", error.Message);
        Assert.Equal(403, (int)error.StatusCode);
        Assert.Equal("Error.ForbiddenAccess", error.MessageKey);
        Assert.Null(error.ResourceSource);
        Assert.Empty(error.MessageArgs);
        Assert.Empty(error.ErrorMessages);
    }

    private sealed record Snapshot(FileAsset Asset, PropertyValues Fields)
    {
        internal Guid Id => Asset.Id;
    }

    private static FileAsset Sample(Guid? ownerId = null, Visibility visibility = Visibility.Public, string? key = null)
        => FileAsset.CreatePending(
            id: Guid.NewGuid(), ownerType: "tIcKeT", ownerId: ownerId,
            originalFileName: "sample original.txt", sanitizedFileName: "sample.txt",
            contentType: "text/plain", declaredSizeBytes: 137L, storageKey: key ?? $"objects/{Guid.NewGuid():N}",
            visibility: visibility, createdByUserId: Guid.NewGuid().ToString(),
            uploadDeadline: DateTimeOffset.UtcNow.AddHours(1));

    private static async Task<Snapshot> Seed(
        RelocationFixture store, bool deleted, string tenant = Tenant, Guid? ownerId = null,
        Visibility visibility = Visibility.Public, ScanStatus? scan = null,
        string? key = null, bool staleMarkers = false, DateTime? previousRevision = null)
    {
        using var db = store.Open(tenant);
        var sample = Sample(ownerId, visibility, key);
        if (scan.HasValue)
            sample.MarkAvailable(137L, scan.Value);
        var entry = db.FileAssets.Add(sample);
        if (previousRevision is { } revision)
            entry.Property(x => x.UpdatedAtUtc).CurrentValue = revision;
        if (deleted || staleMarkers)
        {
            entry.Property(x => x.IsDeleted).CurrentValue = deleted;
            entry.Property(x => x.DeletedOnUtc).CurrentValue = DateTime.UtcNow.AddHours(-1);
            entry.Property(x => x.DeletedBy).CurrentValue = Guid.NewGuid().ToString();
        }
        await db.SaveChangesAsync(TestToken).ConfigureAwait(true);

        using var check = store.Open(tenant);
        Assert.Equal(!deleted, await check.FileAssets.AnyAsync(x => x.Id == sample.Id, TestToken).ConfigureAwait(true));
        var stored = await check.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete])
            .SingleAsync(x => x.Id == sample.Id, TestToken).ConfigureAwait(true);
        Assert.Equal(deleted, stored.IsDeleted);
        if (deleted || staleMarkers)
        {
            Assert.NotNull(stored.DeletedOnUtc);
            Assert.NotNull(stored.DeletedBy);
        }
        return new(stored, check.Entry(stored).CurrentValues.Clone());
    }

    private static async Task<Snapshot> Verify(
        RelocationFixture store, Snapshot before, bool restored, string tenant = Tenant)
    {
        using var db = store.Open(tenant);
        var visible = await db.FileAssets.SingleOrDefaultAsync(x => x.Id == before.Id, TestToken).ConfigureAwait(true);
        if (before.Asset.IsDeleted && !restored)
            Assert.Null(visible);
        else
            Assert.NotNull(visible);

        var stored = visible ?? await db.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete])
            .SingleAsync(x => x.Id == before.Id, TestToken).ConfigureAwait(true);
        CheckState(db, before, stored, restored);
        return new(stored, db.Entry(stored).CurrentValues.Clone());
    }

    private static void CheckTracked(FilesDbContext db, Snapshot before, bool restored)
    {
        var entry = Assert.Single(db.ChangeTracker.Entries<FileAsset>());
        Assert.Equal(EntityState.Unchanged, entry.State);
        CheckState(db, before, entry.Entity, restored);
    }

    private static void CheckState(FilesDbContext db, Snapshot before, FileAsset actual, bool restored)
    {
        if (restored)
        {
            Assert.False(actual.IsDeleted);
            Assert.Null(actual.DeletedOnUtc);
            Assert.Null(actual.DeletedBy);
            Assert.True(actual.UpdatedAtUtc > before.Asset.CreatedAtUtc);
            if (before.Asset.UpdatedAtUtc is { } previous)
                Assert.True(actual.UpdatedAtUtc > previous);
        }

        Assert.Empty(actual.DomainEvents);
        var fields = db.Entry(actual).CurrentValues;
        foreach (var property in before.Fields.Properties)
        {
            if (restored && property.Name is nameof(FileAsset.UpdatedAtUtc) or nameof(FileAsset.IsDeleted)
                or nameof(FileAsset.DeletedOnUtc) or nameof(FileAsset.DeletedBy))
                continue;
            Assert.Equal(before.Fields[property.Name], fields[property.Name]);
        }
    }

    private sealed class Access
    {
        public ICurrentUser Caller { get; } = Substitute.For<ICurrentUser>();
        public RecordingPolicy Policy { get; }
        public FileAccessPolicyRegistry Registry { get; }
        private readonly Guid actor;
        private readonly int registrationReads;

        public Access(string policyOwner = "Ticket", bool isPrivate = true, bool allow = true, Guid? actor = null)
        {
            this.actor = actor ?? Guid.NewGuid();
            Caller.GetUserId().Returns(this.actor);
            Policy = new RecordingPolicy(policyOwner, isPrivate, allow);
            Registry = new([Policy]);
            registrationReads = Policy.MetadataReads;
            Caller.ClearReceivedCalls();
        }

        public void NoInteraction()
        {
            NoDecision();
            Assert.Equal(registrationReads, Policy.MetadataReads);
        }

        public void NoDecision()
        {
            Assert.Empty(Caller.ReceivedCalls());
            NoPolicyDecision();
        }

        public void NoPolicyDecision()
        {
            Assert.Empty(Policy.AttachCalls);
            Assert.Empty(Policy.UnexpectedCalls);
        }

        public void OneDecision(Guid? ownerId, CancellationToken token)
        {
            Caller.Received(1).GetUserId();
            var call = Assert.Single(Policy.AttachCalls);
            Assert.Equal(ownerId, call.OwnerId);
            Assert.Equal(actor.ToString("D"), call.UserId);
            Assert.Equal(token, call.Token);
            Assert.Empty(Policy.UnexpectedCalls);
        }
    }

    private sealed class RecordingPolicy(string ownerType, bool isPrivate, bool allow) : IFileAccessPolicy
    {
        public int MetadataReads { get; private set; }
        public List<(Guid? OwnerId, string UserId, CancellationToken Token)> AttachCalls { get; } = [];
        public List<string> UnexpectedCalls { get; } = [];
        public Func<CancellationToken, Task<bool>> Decide { get; set; } = _ => Task.FromResult(allow);

        public string OwnerType
        {
            get
            {
                MetadataReads++;
                return ownerType;
            }
        }

        public bool RequiresPrivateFiles
        {
            get
            {
                MetadataReads++;
                return isPrivate;
            }
        }

        public Task<bool> CanAttachAsync(Guid? ownerId, string currentUserId, CancellationToken cancellationToken)
        {
            AttachCalls.Add((ownerId, currentUserId, cancellationToken));
            return Decide(cancellationToken);
        }

        public Task<bool> CanReadAsync(
            FileAccessContext context, string currentUserId, CancellationToken cancellationToken)
            => Unexpected(nameof(CanReadAsync));

        public Task<bool> CanDeleteAsync(
            FileAccessContext context, string currentUserId, CancellationToken cancellationToken)
            => Unexpected(nameof(CanDeleteAsync));

        public Task<bool> CanChangeVisibilityAsync(
            FileAccessContext context, string currentUserId, CancellationToken cancellationToken)
            => Unexpected(nameof(CanChangeVisibilityAsync));

        private Task<bool> Unexpected(string method)
        {
            UnexpectedCalls.Add(method);
            throw new InvalidOperationException($"Unexpected owner decision {method}.");
        }
    }

    private sealed class Probe : DbCommandInterceptor, ISaveChangesInterceptor
    {
        internal List<(string Sql, object?[] Values, CancellationToken Token)> Reads { get; } = [];
        internal List<CancellationToken> Saves { get; } = [];
        internal Exception? QueryFailure { get; init; }
        internal Exception? SaveFailure { get; init; }
        internal bool ReportZeroWritten { get; init; }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
            => throw new InvalidOperationException("Unexpected synchronous read.");

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.CommandSource != CommandSource.SaveChanges)
            {
                Reads.Add((command.CommandText, command.Parameters.Cast<DbParameter>()
                    .Select(p => p.Value).ToArray(), cancellationToken));
                if (QueryFailure != null)
                    throw QueryFailure;
            }
            return ValueTask.FromResult(result);
        }

        public InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
            => throw new InvalidOperationException("Unexpected synchronous save.");

        public ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Saves.Add(cancellationToken);
            if (SaveFailure != null)
                throw SaveFailure;
            return ValueTask.FromResult(result);
        }

        public ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(ReportZeroWritten ? 0 : result);

        internal void Check(Guid id, int saves, CancellationToken token)
        {
            var read = Assert.Single(Reads);
            Assert.Equal(token, read.Token);
            // Check the translated predicates without fixing EF aliases or parameter names.
            var where = read.Sql.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase);
            Assert.True(where >= 0, read.Sql);
            var predicate = read.Sql[where..];
            Assert.Matches(@"(?i)\bId\b", predicate);
            Assert.Matches(@"(?i)\bTenantId\b", predicate);
            Assert.True(read.Values.Any(v => Guid.TryParse(v?.ToString(), out var key) && key == id)
                || predicate.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase), read.Sql);
            Assert.Equal(saves, Saves.Count);
            Assert.All(Saves, actual => Assert.Equal(token, actual));
        }
    }
}
