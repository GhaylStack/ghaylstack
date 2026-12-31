using System.Net;
using Files.Tests.Services;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Features.v1.RequestUploadUrl;
using GhaylStack.Modules.Files.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using NSubstitute;
using static Files.Tests.Acceptance.UploadRequestScope;

namespace Files.Tests.Acceptance;

public sealed class RequestUploadUrlPersistenceTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task NonpositiveLifetimeIsRejectedAfterPreviewWithoutRecheckingIdentity(int minutes)
    {
        using var attempt = new Attempt(minutes);
        await attempt.InitializeAsync();
        var error = await Assert.ThrowsAsync<ForbiddenException>(() => attempt.RequestAsync(Stop));

        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal("Error.ForbiddenAccess", error.MessageKey);
        attempt.Caller.Received(1).GetTenant();
        attempt.Caller.Received(1).GetUserId();
        attempt.Caller.Received(1).IsAuthenticated();
        Assert.Empty(attempt.Storage.ReceivedCalls());
        await attempt.VerifyAsync(saveReached: false, committed: false, Stop);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnfinishedSigningNeverTracksAFileAndPropagatesFailure(bool cancel)
    {
        using var attempt = new Attempt();
        await attempt.InitializeAsync();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<PresignedUploadUrl>(TaskCreationOptions.RunContinuationsAsynchronously);
        attempt.Sign = () =>
        {
            entered.SetResult();
            return release.Task;
        };

        var pending = attempt.RequestAsync(source.Token);
        try
        {
            var first = await Task.WhenAny(entered.Task, pending).WaitAsync(TimeSpan.FromSeconds(10), Stop);
            if (first == pending)
                await pending;
            Assert.Same(entered.Task, first);
            Assert.False(pending.IsCompleted);
            Assert.Empty(attempt.Db.ChangeTracker.Entries());
            Assert.Empty(attempt.Saves);
            if (cancel)
            {
                await source.CancelAsync();
                release.SetCanceled(source.Token);
                var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => pending.WaitAsync(TimeSpan.FromSeconds(10), Stop));
                Assert.Equal(source.Token, error.CancellationToken);
            }
            else
            {
                var failure = new IOException("Signing failed.");
                release.SetException(failure);
                var error = await Assert.ThrowsAsync<IOException>(() => pending.WaitAsync(TimeSpan.FromSeconds(10), Stop));
                Assert.Same(failure, error);
            }
        }
        finally
        {
            release.TrySetResult(attempt.Grant);
        }

        Assert.Empty(attempt.Db.ChangeTracker.Entries());
        await attempt.VerifyAsync(saveReached: false, committed: false, source.Token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveFaultPropagatesWithoutRetryOrCompensation(bool afterCommit)
    {
        using var attempt = new Attempt();
        await attempt.InitializeAsync();
        var failure = new IOException("Save failed.");
        if (afterCommit)
            attempt.AfterSave = failure;
        else
            attempt.BeforeSave = _ => ValueTask.FromException(failure);

        var error = await Assert.ThrowsAsync<IOException>(() => attempt.RequestAsync(Stop));
        Assert.Same(failure, error);
        await attempt.VerifyAsync(saveReached: true, committed: afterCommit, Stop);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationDuringSaveOrAfterASuccessfulSignatureLeavesNoDurableRow(bool duringSave)
    {
        using var attempt = new Attempt();
        await attempt.InitializeAsync();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        if (duringSave)
        {
            attempt.BeforeSave = async token =>
            {
                await source.CancelAsync();
                token.ThrowIfCancellationRequested();
            };
        }
        else
        {
            attempt.Sign = async () =>
            {
                await source.CancelAsync();
                return attempt.Grant;
            };
        }

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => attempt.RequestAsync(source.Token));
        Assert.Equal(source.Token, error.CancellationToken);
        Assert.Equal(EntityState.Added, Assert.Single(attempt.Db.ChangeTracker.Entries<FileAsset>()).State);
        // The scoped context checks an already canceled token before entering EF's save interceptor.
        await attempt.VerifyAsync(saveReached: duringSave, committed: false, source.Token);
    }

    [Fact]
    public async Task SuccessfulSaveWithZeroReportedRowsStillReturnsTheProvidersExactGrant()
    {
        using var attempt = new Attempt { ReportZero = true };
        await attempt.InitializeAsync();
        var response = await attempt.RequestAsync(Stop);

        Assert.Equal(7, response.FileAssetId.Version);
        Assert.Same(attempt.Grant.Url, response.UploadUrl);
        Assert.Same(attempt.Grant.RequiredHeaders, response.RequiredHeaders);
        Assert.True(attempt.Grant.ExpiresAt.EqualsExact(response.ExpiresAt));
        Assert.Equal(response.FileAssetId, Assert.Single(attempt.Db.ChangeTracker.Entries<FileAsset>()).Entity.Id);
        await attempt.VerifyAsync(saveReached: true, committed: true, Stop);
    }

    // Keep the default interface property out of the proxy. Attachment decisions remain observable.
    private sealed class PersonalOwner(IFileAccessPolicy decisions) : IFileAccessPolicy
    {
        public string OwnerType => decisions.OwnerType;
        public bool RequiresPrivateFiles => false;

        public Task<bool> CanAttachAsync(Guid? ownerId, string currentUserId, CancellationToken cancellationToken) =>
            decisions.CanAttachAsync(ownerId, currentUserId, cancellationToken);

        public Task<bool> CanReadAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken) =>
            decisions.CanReadAsync(context, currentUserId, cancellationToken);

        public Task<bool> CanDeleteAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken) =>
            decisions.CanDeleteAsync(context, currentUserId, cancellationToken);
    }

    private sealed class Attempt : SaveChangesInterceptor, IDisposable
    {
        private readonly RelocationFixture _store = new();
        private readonly IFileAccessPolicy _policy = Substitute.For<IFileAccessPolicy>();
        private readonly IQuotaService _quota = Substitute.For<IQuotaService>();
        private readonly RequestUploadUrlCommandHandler _handler;
        private readonly int _minutes;
        internal FilesDbContext Db { get; }
        internal ICurrentUser Caller { get; } = Substitute.For<ICurrentUser>();
        internal IStorageService Storage { get; } = Substitute.For<IStorageService>();
        internal PresignedUploadUrl Grant { get; } = new(
            new Uri("https://upload.invalid/temporary"),
            new Dictionary<string, string>(StringComparer.Ordinal) { ["X-Upload-Mode"] = "create" },
            new DateTimeOffset(2099, 1, 2, 3, 4, 5, TimeSpan.FromHours(4)));
        internal Func<Task<PresignedUploadUrl>>? Sign { get; set; }
        internal Func<CancellationToken, ValueTask>? BeforeSave { get; set; }
        internal Exception? AfterSave { get; set; }
        internal bool ReportZero { get; init; }
        internal List<CancellationToken> Saves { get; } = [];

        internal Attempt(int minutes = LifetimeMinutes)
        {
            _minutes = minutes;
            Db = _store.Open(Tenant, this);
            Caller.GetTenant().Returns(Tenant);
            Caller.GetUserId().Returns(Actor);
            Caller.IsAuthenticated().Returns(true);
            _policy.OwnerType.Returns("MyFiles");
            _policy.CanAttachAsync(Guid.Empty, Actor.ToString("D"), Arg.Any<CancellationToken>()).Returns(true);
            _quota.CheckAsync(Tenant, QuotaResource.StorageBytes, Sample.SizeBytes, Arg.Any<CancellationToken>())
                .Returns(QuotaCheckResult.Unlimited(QuotaResource.StorageBytes, 5));
            Storage.GenerateUploadUrlAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long>(),
                Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(_ => Sign?.Invoke() ?? Task.FromResult(Grant));
            var options = new FilesOptions
            {
                UploadUrlTtlMinutes = minutes,
                Categories = { ["Document"] = new() { MaxBytes = DocumentLimit, AllowedExtensions = [".pdf"] } }
            };
            var registry = new FileAccessPolicyRegistry([new PersonalOwner(_policy)]);
            _handler = new(Db, Storage, registry, _quota, Caller, Options.Create(options));
        }

        internal Task InitializeAsync() => _store.InitializeAsync();

        internal Task<PresignedUploadResponse> RequestAsync(CancellationToken token) =>
            _handler.Handle(Sample with { OwnerType = "mYfIlEs", OwnerId = Guid.Empty }, token).AsTask();

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
            => throw new InvalidOperationException("Unexpected synchronous save.");

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Saves.Add(cancellationToken);
            Assert.Equal(EntityState.Added, Assert.Single(Db.ChangeTracker.Entries<FileAsset>()).State);
            if (BeforeSave is not null)
                await BeforeSave(cancellationToken).ConfigureAwait(false);
            return result;
        }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (AfterSave is not null)
                return ValueTask.FromException<int>(AfterSave);
            return ValueTask.FromResult(ReportZero ? 0 : result);
        }

        internal async Task VerifyAsync(bool saveReached, bool committed, CancellationToken token)
        {
            await _policy.Received(1).CanAttachAsync(Guid.Empty, Actor.ToString("D"), token).ConfigureAwait(true);
            Assert.Single(_quota.ReceivedCalls());
            await _quota.Received(1).CheckAsync(Tenant, QuotaResource.StorageBytes, Sample.SizeBytes, token)
                .ConfigureAwait(true);
            if (_minutes > 0)
            {
                Assert.Single(Storage.ReceivedCalls());
                await Storage.Received(1).GenerateUploadUrlAsync(
                    Arg.Is<string>(key => ManagedUploadKeys.IsPending(key, Tenant, DocumentLimit)), "application/pdf",
                    DocumentLimit, TimeSpan.FromMinutes(_minutes), token).ConfigureAwait(true);
            }
            if (saveReached)
                Assert.Equal(token, Assert.Single(Saves));
            else
                Assert.Empty(Saves);
            if (_minutes <= 0)
                Assert.Empty(Db.ChangeTracker.Entries());

            foreach (var tenant in new[] { Tenant, OtherTenant })
            {
                using var read = _store.Open(tenant);
                var rows = await read.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete])
                    .AsNoTracking().ToListAsync(Stop).ConfigureAwait(true);
                if (!committed || tenant != Tenant)
                {
                    Assert.Empty(rows);
                    continue;
                }

                var row = Assert.Single(rows);
                Assert.Equal(Assert.Single(Db.ChangeTracker.Entries<FileAsset>()).Entity.Id, row.Id);
                Assert.Equal("mYfIlEs", row.OwnerType);
                Assert.Equal(Guid.Empty, row.OwnerId);
                Assert.Equal(FileAssetStatus.PendingUpload, row.Status);
                Assert.False(row.IsDeleted);
                await Storage.Received(1).GenerateUploadUrlAsync(row.StorageKey, "application/pdf",
                    DocumentLimit, TimeSpan.FromMinutes(_minutes), token).ConfigureAwait(true);
            }
        }

        public void Dispose()
        {
            Db.Dispose();
            _store.Dispose();
        }
    }
}
