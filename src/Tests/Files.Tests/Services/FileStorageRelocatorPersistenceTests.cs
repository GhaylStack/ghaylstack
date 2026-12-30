using System.Data.Common;
using System.Net;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Services;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;
using static Files.Tests.Services.RelocationFixture;

namespace Files.Tests.Services;

public sealed class FileStorageRelocatorPersistenceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task P1_InvisibleRowDoesNotInvokeCallback(bool inOtherTenant)
    {
        using var f = new RelocationFixture();
        await f.InitializeAsync();
        var other = inOtherTenant ? await f.SeedAsync(OtherTenant) : null;
        await using var db = f.Open();
        var invoked = false;

        var result = await f.Create(db).ApplyAsync(f.Id, _ => invoked = true, Token);

        Assert.Null(result);
        Assert.False(invoked);
        Assert.Null(await f.ReadAsync());
        if (other is not null)
            SameRow(other, await f.ReadAsync(OtherTenant));
        f.AssertIdle();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task P2_DeclinedMutationOrAcceptedNoOpPreservesRevision(bool decline)
    {
        using var f = new RelocationFixture();
        await f.InitializeAsync();
        var before = await f.SeedAsync();
        await using var db = f.Open();

        var result = await f.Create(db).ApplyAsync(f.Id, asset =>
        {
            if (decline)
                asset.ChangeVisibility(Visibility.Public);
            return !decline;
        }, Token);

        SameRow(before, result);
        SameRow(before, await f.ReadAsync());
        f.AssertIdle();
    }

    [Theory]
    [InlineData("key")]
    [InlineData("visibility")]
    [InlineData("exception")]
    public async Task P3_RejectsIllegalChangesAndPropagatesCallbackFailure(string mutation)
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync();
        await using var db = f.Open();
        var sentinel = new IOException("Mutation failed.");

        var error = await Record.ExceptionAsync(() => f.Create(db).ApplyAsync(f.Id, file =>
        {
            if (mutation == "key")
                file.RelocateStorage(f.NewKey);
            else if (mutation == "visibility")
                file.ChangeVisibility((Visibility)int.MaxValue);
            else
                throw sentinel;
            return true;
        }, Token));

        if (mutation == "exception")
            Assert.Same(sentinel, error);
        else
            Assert.IsType<InvalidOperationException>(error);
        SameRow(before, await f.ReadAsync());
        f.Storage.HasBytes(f.OldKey);
        f.Storage.Absent(f.NewKey);
        f.AssertIdle();
    }

    [Theory]
    [InlineData(Visibility.Private, Visibility.Public)]
    [InlineData(Visibility.Public, Visibility.Private)]
    public async Task P4_ProvenWriterMovesExactBytesAndEmitsOneChange(Visibility original, Visibility next)
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync(visibility: original);
        var target = f.Key(Tenant, next);
        await using var db = f.Open();

        var result = await f.Create(db).ApplyAsync(f.Id, file =>
        {
            file.ChangeVisibility(next);
            return true;
        }, Token);

        var committed = Assert.IsType<FileAsset>(await f.ReadAsync());
        SameRow(committed, result);
        AssertAdvanced(before, committed);
        Assert.Equal(next, committed.Visibility);
        Assert.Equal(Leaf, committed.FileName);
        SameKey(target, committed.StorageKey);
        f.AssertEvent(before, committed);
        SameKey(target, Assert.Single(f.Storage.Creates));
        SameKey(before.StorageKey, Assert.Single(f.Storage.Retirements));
        f.Storage.Absent(before.StorageKey);
        f.Storage.HasBytes(target);
        Assert.Single(f.Storage.Objects);
        Assert.Empty(f.Storage.Discards);
        Assert.Empty(f.Storage.Scans);
    }

    [Fact]
    public async Task P5_AlreadyPublicKeyOnlyNeedsMetadataCorrection()
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync(key: f.NewKey);
        await using var db = f.Open();

        var result = await f.Create(db).ApplyAsync(f.Id, Publish, Token);

        var committed = Assert.IsType<FileAsset>(await f.ReadAsync());
        SameRow(committed, result);
        AssertAdvanced(before, committed);
        SameKey(f.NewKey, committed.StorageKey);
        Assert.Equal(Visibility.Public, committed.Visibility);
        f.Storage.HasBytes(f.NewKey);
        Assert.Single(f.Storage.Objects);
        Assert.Empty(f.Storage.Creates);
        Assert.Empty(f.Storage.Retirements);
        Assert.Empty(f.Storage.Discards);
        Assert.Empty(f.Writer.Attempts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task P6_RestorableReferenceBlocksMove(bool holdsSource)
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync();
        var protectedKey = holdsSource ? f.OldKey : f.NewKey;
        await f.SeedAsync(key: protectedKey, id: Guid.NewGuid(), deleted: true);
        if (!holdsSource)
            f.Storage.Objects.Add(protectedKey, Body);
        await using var db = f.Open();

        Unavailable(await Record.ExceptionAsync(() => f.Create(db).ApplyAsync(f.Id, Publish, Token)));

        SameRow(before, await f.ReadAsync());
        f.Storage.HasBytes(f.OldKey);
        f.Storage.HasBytes(protectedKey);
        Assert.Empty(f.Storage.Creates);
        Assert.Empty(f.Storage.Discards);
        Assert.Empty(f.Storage.Retirements);
        Assert.Empty(f.Writer.Attempts);
    }

    [Fact]
    public async Task P6_NewReferenceAfterPublicationPreventsCompensation()
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync();
        var other = Guid.NewGuid();
        var takeover = new ClaimOnRecovery(f, other);
        f.Storage.Url = _ =>
        {
            takeover.Armed = true;
            return string.Empty;
        };
        await using var db = f.Open(interceptor: takeover);

        Unavailable(await Record.ExceptionAsync(() => f.Create(db).ApplyAsync(f.Id, Publish, Token)));

        SameRow(before, await f.ReadAsync());
        var claimant = Assert.IsType<FileAsset>(await f.ReadAsync(id: other));
        SameKey(f.NewKey, claimant.StorageKey);
        SameKey(f.NewKey, Assert.Single(f.Storage.Creates));
        f.Storage.HasBytes(f.OldKey);
        f.Storage.HasBytes(f.NewKey);
        Assert.Empty(f.Storage.Retirements);
        Assert.Empty(f.Storage.Discards);
        Assert.Empty(f.Writer.Attempts);
    }

    [Theory]
    [InlineData("empty", false)]
    [InlineData("query", false)]
    [InlineData("other", false)]
    [InlineData("empty", true)]
    [InlineData("query", true)]
    [InlineData("other", true)]
    public async Task P7_InvalidReferenceOnlyCompensatesOwnedCopy(string badUrl, bool existing)
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync();
        if (existing)
            f.Storage.Objects.Add(f.NewKey, Body);
        f.Storage.Url = key => badUrl switch
        {
            "empty" => string.Empty,
            "query" => "/files/" + key + "?test=1",
            _ => "/files/" + f.OldKey
        };
        await using var db = f.Open();

        Unavailable(await Record.ExceptionAsync(() => f.Create(db).ApplyAsync(f.Id, Publish, Token)));

        SameRow(before, await f.ReadAsync());
        f.Storage.HasBytes(f.OldKey);
        Assert.Contains("url", f.Storage.Calls);
        Assert.Empty(f.Writer.Attempts);
        Assert.Empty(f.Storage.Discards);
        if (existing)
        {
            f.Storage.HasBytes(f.NewKey);
            Assert.Empty(f.Storage.Creates);
            Assert.Empty(f.Storage.Retirements);
        }
        else
        {
            f.Storage.Absent(f.NewKey);
            SameKey(f.NewKey, Assert.Single(f.Storage.Creates));
            SameKey(f.NewKey, Assert.Single(f.Storage.Retirements));
        }
    }

    [Fact]
    public async Task P8_UnknownHistoryPublishesOnlyScannedSnapshotAndHoldsOldBytes()
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync();
        await using var db = f.Open();
        var relocator = f.Create(db, known: false);

        var result = await relocator.ApplyAsync(f.Id, Publish, Token);

        var committed = Assert.IsType<FileAsset>(await f.ReadAsync());
        SameRow(committed, result);
        AssertAdvanced(before, committed);
        Assert.Equal(Visibility.Public, committed.Visibility);
        Assert.NotEqual(Leaf, committed.FileName);
        Assert.Equal(Path.GetFileName(committed.FileName), committed.FileName);
        SameKey(StorageKeyBuilder.Build(Tenant, before.OwnerType, f.Id, committed.FileName, f.Clock.Origin,
            Visibility.Public), committed.StorageKey);
        f.AssertEvent(before, committed);
        var snapshot = Assert.Single(f.Storage.Scans);
        Assert.True(snapshot.StartsWith("staging/", StringComparison.Ordinal), "Expected a protected snapshot.");
        SameKey(snapshot, Assert.Single(f.Storage.Discards));
        Assert.Collection(f.Storage.Creates, key => SameKey(snapshot, key), key => SameKey(committed.StorageKey, key));
        f.Storage.Absent(snapshot);
        f.Storage.HasBytes(f.OldKey);
        f.Storage.HasBytes(committed.StorageKey);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            relocator.DeleteIfUnreferencedAsync(f.Id, f.OldKey, Token));
        Assert.Empty(f.Storage.Retirements);
        f.Storage.HasBytes(f.OldKey);
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("uncertain")]
    [InlineData("infected")]
    public async Task P9_UnsuccessfulSnapshotNeverPublishesAndOnlyDiscardsOwnedBytes(string fault)
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync();
        var sentinel = new IOException("Snapshot unavailable.");
        if (fault == "refused")
            f.Storage.RefuseCreation = key => f.Storage.Objects.TryAdd(key, Body);
        else if (fault == "uncertain")
            f.Storage.AfterCreate = _ => throw sentinel;
        else
            f.Storage.Verdict = ScanStatus.Infected;
        await using var db = f.Open();

        var error = await Record.ExceptionAsync(() => f.Create(db, known: false).ApplyAsync(f.Id, Publish, Token));

        if (fault == "uncertain")
        {
            Assert.Same(sentinel, error);
            Assert.Contains(1825, f.Logger.Events);
        }
        else
            Unavailable(error);
        SameRow(before, await f.ReadAsync());
        Assert.Empty(f.Writer.Attempts);
        f.Storage.HasBytes(f.OldKey);
        f.Storage.Absent(f.NewKey);
        Assert.Empty(f.Storage.Retirements);
        var snapshot = Assert.Single(f.Storage.Creates);
        Assert.True(snapshot.StartsWith("staging/", StringComparison.Ordinal), "Expected a protected snapshot.");
        if (fault == "infected")
        {
            SameKey(snapshot, Assert.Single(f.Storage.Scans));
            SameKey(snapshot, Assert.Single(f.Storage.Discards));
            f.Storage.Absent(snapshot);
        }
        else
        {
            Assert.Empty(f.Storage.Scans);
            Assert.Empty(f.Storage.Discards);
            f.Storage.HasBytes(snapshot);
        }
    }

    [Theory]
    [InlineData("clean", true)]
    [InlineData("clean", false)]
    [InlineData("infected", true)]
    [InlineData("infected", false)]
    [InlineData("error", true)]
    [InlineData("error", false)]
    public async Task P10_SnapshotCleanupFailureDoesNotChangeScanOutcome(string outcome, bool throws)
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync();
        var sentinel = new IOException("Scan failed.");
        if (outcome == "error")
            f.Storage.ScanFailure = sentinel;
        else if (outcome == "infected")
            f.Storage.Verdict = ScanStatus.Infected;
        if (throws)
            f.Storage.DiscardFailure = new IOException("Discard failed.");
        else
            f.Storage.KeepSnapshot = true;
        await using var db = f.Open();
        var relocator = f.Create(db, known: false);

        if (outcome == "clean")
        {
            var result = await relocator.ApplyAsync(f.Id, Publish, Token);
            var committed = Assert.IsType<FileAsset>(await f.ReadAsync());
            SameRow(committed, result);
            AssertAdvanced(before, committed);
            Assert.Equal(Visibility.Public, committed.Visibility);
            f.Storage.HasBytes(committed.StorageKey);
            f.AssertEvent(before, committed);
        }
        else
        {
            var error = await Record.ExceptionAsync(() => relocator.ApplyAsync(f.Id, Publish, Token));
            if (outcome == "error")
                Assert.Same(sentinel, error);
            else
                Unavailable(error);
            SameRow(before, await f.ReadAsync());
            Assert.Empty(f.Writer.Attempts);
            Assert.Single(f.Storage.Creates);
        }

        var snapshot = Assert.Single(f.Storage.Scans);
        SameKey(snapshot, Assert.Single(f.Storage.Discards));
        f.Storage.HasBytes(snapshot);
        f.Storage.HasBytes(f.OldKey);
        Assert.Empty(f.Storage.Retirements);
        Assert.Contains(1825, f.Logger.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task P11_LostRaceOrUnacknowledgedWriteCannotBeCompensated(bool uncertain)
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync();
        var sentinel = new IOException("Creation result unavailable.");
        if (uncertain)
            f.Storage.AfterCreate = _ => throw sentinel;
        f.Storage.RefuseCreation = key =>
        {
            Assert.True(f.Storage.Heads.Contains(key), "Expected observation before conditional publication.");
            return !uncertain && f.Storage.Objects.TryAdd(key, Body);
        };
        await using var db = f.Open();

        var error = await Record.ExceptionAsync(() => f.Create(db).ApplyAsync(f.Id, Publish, Token));

        if (uncertain)
        {
            Assert.Same(sentinel, error);
            Assert.Contains(1822, f.Logger.Events);
        }
        else
            Unavailable(error);
        SameRow(before, await f.ReadAsync());
        SameKey(f.NewKey, Assert.Single(f.Storage.Creates));
        Assert.Empty(f.Storage.Retirements);
        Assert.Empty(f.Storage.Discards);
        Assert.Empty(f.Writer.Attempts);
        f.Storage.HasBytes(f.OldKey);
        f.Storage.HasBytes(f.NewKey);
    }

    [Fact]
    public async Task P11_UnprovenHistoryCannotAdoptIdenticalExistingDestination()
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync();
        string? destination = null;
        f.Storage.BeforeHead = key =>
        {
            if (destination is null && key.StartsWith("public/", StringComparison.Ordinal))
            {
                destination = key;
                f.Storage.Objects.Add(key, Body);
            }
        };
        await using var db = f.Open();

        Unavailable(await Record.ExceptionAsync(() => f.Create(db, known: false).ApplyAsync(f.Id, Publish, Token)));

        SameRow(before, await f.ReadAsync());
        Assert.NotNull(destination);
        f.Storage.HasBytes(destination);
        f.Storage.HasBytes(f.OldKey);
        Assert.Empty(f.Writer.Attempts);
        Assert.Empty(f.Storage.Retirements);
        Assert.False(f.Storage.Creates.Exists(key => key == destination), "Unexpected destination write.");
        Assert.All(f.Storage.Creates, key => f.Storage.Absent(key));
        Assert.Empty(f.Storage.Creates.Except(f.Storage.Discards));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task P12_SelectionChangeOrCancellationCannotPublishOrMaskFailure(bool drift)
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync();
        var selection = new TenantSelection();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        f.Storage.RefuseRetirement = true;
        f.Storage.AfterCreate = _ =>
        {
            if (drift)
                selection.Current = Accessor(OtherTenant);
            else
                return source.CancelAsync();
            return Task.CompletedTask;
        };
        await using var db = f.Open();

        var error = await Record.ExceptionAsync(() => f.Create(db, selection: selection)
            .ApplyAsync(f.Id, Publish, source.Token));

        if (drift)
        {
            Assert.IsType<UnauthorizedAccessException>(error);
            Assert.Empty(f.Storage.Retirements);
        }
        else
        {
            Assert.IsAssignableFrom<OperationCanceledException>(error);
            Assert.All(f.Storage.Retirements, key => SameKey(f.NewKey, key));
        }
        SameRow(before, await f.ReadAsync());
        SameKey(f.NewKey, Assert.Single(f.Storage.Creates));
        f.Storage.HasBytes(f.OldKey);
        f.Storage.HasBytes(f.NewKey);
        Assert.Empty(f.Writer.Attempts);
        Assert.Empty(f.Storage.Discards);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task P13_ActiveAndRestorableReferencesWinOverDeletion(bool deleted)
    {
        using var f = new RelocationFixture();
        await f.InitializeAsync();
        var before = await f.SeedAsync(deleted: deleted);
        f.Storage.Objects.Add(f.OldKey, Body);
        await using var db = f.Open();

        await f.Create(db).DeleteIfUnreferencedAsync(f.Id, f.OldKey, Token);

        if (deleted)
            Assert.Null(await f.ReadAsync());
        else
            SameRow(before, await f.ReadAsync());
        f.Storage.HasBytes(f.OldKey);
        f.AssertIdle();
    }

    [Fact]
    public async Task P13_DelayedDeletionCannotRemoveRestoredKeyAfterReversal()
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync();
        await using var db = f.Open();
        var mover = f.Create(db);
        await mover.ApplyAsync(f.Id, Publish, Token);
        var restored = await mover.ApplyAsync(f.Id, file =>
        {
            file.ChangeVisibility(Visibility.Private);
            return true;
        }, Token);
        var calls = f.Storage.Calls.Count;

        await mover.DeleteIfUnreferencedAsync(f.Id, before.StorageKey, Token);

        var committed = Assert.IsType<FileAsset>(await f.ReadAsync());
        SameRow(committed, restored);
        SameKey(before.StorageKey, committed.StorageKey);
        Assert.Equal(Visibility.Private, committed.Visibility);
        Assert.Equal(calls, f.Storage.Calls.Count);
        Assert.Equal(2, f.Writer.Attempts.Count);
        Assert.Collection(f.Storage.Retirements, key => SameKey(f.OldKey, key), key => SameKey(f.NewKey, key));
        f.Storage.HasBytes(f.OldKey);
        f.Storage.Absent(f.NewKey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task P13_AbsentKeyIsIdempotentOnlyForNamedFile(bool wrongFile)
    {
        using var f = new RelocationFixture();
        var current = await f.PrepareAsync(visibility: Visibility.Public);
        var old = wrongFile
            ? StorageKeyBuilder.Build(Tenant, current.OwnerType, Guid.NewGuid(), Leaf, f.Clock.Origin, Visibility.Private)
            : f.OldKey;
        await using var db = f.Open();

        var error = await Record.ExceptionAsync(() => f.Create(db).DeleteIfUnreferencedAsync(f.Id, old, Token));

        if (wrongFile)
            Assert.IsType<UnauthorizedAccessException>(error);
        else
        {
            Assert.Null(error);
            SameKey(old, Assert.Single(f.Storage.Heads));
        }
        SameRow(current, await f.ReadAsync());
        Assert.Empty(f.Storage.Retirements);
        Assert.Empty(f.Writer.Attempts);
        f.Storage.Absent(old);
        f.Storage.HasBytes(f.NewKey);
    }

    [Theory]
    [InlineData("verified")]
    [InlineData("no-row")]
    [InlineData("no-retirement")]
    [InlineData("historical")]
    [InlineData("lineage")]
    [InlineData("unknown")]
    [InlineData("changed")]
    [InlineData("refusal")]
    [InlineData("survivor")]
    public async Task P14_OnlyProvenPredecessorMayBeRetiredAndAbsenceMustBeConfirmed(string scenario)
    {
        using var f = new RelocationFixture();
        await f.InitializeAsync();
        var current = scenario == "no-row" ? null : await f.SeedAsync(visibility: Visibility.Public);
        var old = scenario switch
        {
            "historical" => f.HistoricalKey,
            "lineage" => StorageKeyBuilder.Build(Tenant, "MyFiles", f.Id, "other.pdf", f.Clock.Origin, Visibility.Private),
            _ => f.OldKey
        };
        var oldBytes = Body;
        if (scenario == "changed")
            oldBytes[0] ^= 1;
        f.Storage.Objects.Add(old, oldBytes.ToArray());
        f.Storage.Objects.Add(f.NewKey, Body);
        f.Storage.RefuseRetirement = scenario == "refusal";
        f.Storage.KeepRetiredObject = scenario == "survivor";
        await using var db = f.Open();
        var mover = f.Create(db, known: scenario != "unknown", canRetire: scenario != "no-retirement");

        var error = await Record.ExceptionAsync(() => mover.DeleteIfUnreferencedAsync(f.Id, old, Token));

        if (scenario == "verified")
        {
            Assert.Null(error);
            f.Storage.Absent(old);
            Assert.True(f.Storage.Calls.LastIndexOf("head") > f.Storage.Calls.LastIndexOf("retire"));
            SameKey(old, f.Storage.Heads[^1]);
        }
        else
        {
            if (scenario == "changed")
                Assert.IsType<IOException>(error);
            else
                Assert.IsType<InvalidOperationException>(error);
            f.Storage.HasBytes(old, oldBytes);
        }
        if (scenario is "verified" or "refusal" or "survivor")
            SameKey(old, Assert.Single(f.Storage.Retirements));
        else
            Assert.Empty(f.Storage.Retirements);
        f.Storage.HasBytes(f.NewKey);
        Assert.Empty(f.Writer.Attempts);
        Assert.Empty(f.Storage.Creates);
        Assert.Empty(f.Storage.Discards);
        if (current is null)
            Assert.Null(await f.ReadAsync());
        else
            SameRow(current, await f.ReadAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task P15_CommitAcknowledgementLostDoesNotDeleteDurableDestination(bool cancel)
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var fault = new CommitFault(afterCommit: true, async () =>
        {
            if (cancel)
            {
                await source.CancelAsync().ConfigureAwait(false);
                source.Token.ThrowIfCancellationRequested();
            }
            throw new IOException("Commit acknowledgement lost.");
        });
        await using var db = f.Open(interceptor: fault);
        var mover = f.Create(db);

        FileAsset? result = null;
        if (cancel)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => mover.ApplyAsync(f.Id, Publish, source.Token));
        else
            result = await mover.ApplyAsync(f.Id, Publish, source.Token);

        Assert.True(fault.Fired);
        var committed = Assert.IsType<FileAsset>(await f.ReadAsync());
        if (!cancel)
            SameRow(committed, result);
        AssertAdvanced(before, committed);
        SameKey(f.NewKey, committed.StorageKey);
        Assert.Equal(Visibility.Public, committed.Visibility);
        f.AssertEvent(before, committed);
        SameKey(f.NewKey, Assert.Single(f.Storage.Creates));
        f.Storage.HasBytes(f.NewKey);
        Assert.Empty(f.Storage.Discards);
        if (f.Storage.Retirements.Count == 0)
            f.Storage.HasBytes(f.OldKey);
        else
        {
            SameKey(f.OldKey, Assert.Single(f.Storage.Retirements));
            f.Storage.Absent(f.OldKey);
        }
    }

    [Theory]
    [InlineData("verified")]
    [InlineData("compensation-failure")]
    [InlineData("source-changed")]
    public async Task P16_PreCommitFailureOnlyCompensatesVerifiedBytes(string scenario)
    {
        using var f = new RelocationFixture();
        var before = await f.PrepareAsync();
        var sentinel = new IOException("Commit refused.");
        var expectedSource = Body;
        f.Storage.RefuseRetirement = scenario == "compensation-failure";
        var fault = new CommitFault(afterCommit: false, () =>
        {
            if (scenario == "source-changed")
            {
                expectedSource[0] ^= 1;
                f.Storage.Objects[f.OldKey] = expectedSource.ToArray();
            }
            throw sentinel;
        });
        await using var db = f.Open(interceptor: fault);

        var error = await Record.ExceptionAsync(() => f.Create(db).ApplyAsync(f.Id, Publish, Token));

        Assert.True(fault.Fired);
        Assert.Same(sentinel, error);
        SameRow(before, await f.ReadAsync());
        var attempted = Assert.Single(f.Writer.Attempts);
        SameKey(f.OldKey, attempted.OldStorageKey);
        SameKey(f.NewKey, attempted.NewStorageKey);
        SameKey(f.NewKey, Assert.Single(f.Storage.Creates));
        Assert.Empty(f.Storage.Discards);
        f.Storage.HasBytes(f.OldKey, expectedSource);
        if (scenario == "verified")
            f.Storage.Absent(f.NewKey);
        else
        {
            f.Storage.HasBytes(f.NewKey);
            Assert.Contains(1822, f.Logger.Events);
        }
        if (scenario == "source-changed")
            Assert.Empty(f.Storage.Retirements);
        else
            SameKey(f.NewKey, Assert.Single(f.Storage.Retirements));
    }

    private static void Unavailable(Exception? error) =>
        Assert.Equal(HttpStatusCode.ServiceUnavailable, Assert.IsType<CustomException>(error).StatusCode);

    private sealed class TenantSelection : IMultiTenantContextAccessor<AppTenantInfo>
    {
        public StaticMultiTenantContextAccessor<AppTenantInfo> Current { get; set; } = Accessor(Tenant);
        public IMultiTenantContext<AppTenantInfo> MultiTenantContext => Current.MultiTenantContext;
        IMultiTenantContext IMultiTenantContextAccessor.MultiTenantContext => MultiTenantContext;
    }

    private sealed class CommitFault(bool afterCommit, Func<Task> fail) : DbTransactionInterceptor
    {
        internal bool Fired { get; private set; }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            if (!afterCommit && !Fired)
            {
                Fired = true;
                await fail().ConfigureAwait(false);
            }
            return result;
        }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (!afterCommit || Fired)
                return Task.CompletedTask;
            Fired = true;
            return fail();
        }
    }

    // A claim inserted before rollback on the same SQLite connection would
    // disappear with the failed move. Save it just before the recovery read.
    private sealed class ClaimOnRecovery(RelocationFixture fixture, Guid other) : DbCommandInterceptor
    {
        internal bool Armed { get; set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (Armed)
            {
                Armed = false;
                await fixture.SeedAsync(key: fixture.NewKey, id: other, visibility: Visibility.Public).ConfigureAwait(false);
            }
            return result;
        }
    }
}
