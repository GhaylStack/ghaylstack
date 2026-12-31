using Files.Tests.Services;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Framework.Web.Mediator.Behaviors;
using GhaylStack.Modules.Files;
using GhaylStack.Modules.Files.Authorization;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Features.v1.RequestUploadUrl;
using GhaylStack.Modules.Files.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Files.Tests.Acceptance;

internal sealed class UploadRequestScope : IDisposable
{
    internal const string Tenant = "acme";
    internal const string OtherTenant = "globex";
    internal const long DocumentLimit = 73;
    internal const long ImageLimit = 19;
    internal const int LifetimeMinutes = 7;
    internal static readonly Guid Actor = new("10000000-0000-4000-a000-000000000001");
    internal static readonly Guid Owner = new("20000000-0000-4000-a000-000000000002");
    internal static CancellationToken Stop => TestContext.Current.CancellationToken;
    internal static RequestUploadUrlCommand Sample => new(
        "tIcKeT", Owner, "draft.PdF", "image/png", 13, Visibility.Private, "dOcUmEnT");

    private readonly RelocationFixture _store = new();
    private readonly SaveProbe _saves = new();
    private readonly FilesDbContext _db;
    private readonly ValidationBehavior<RequestUploadUrlCommand, PresignedUploadResponse> _validation =
        new([new RequestUploadUrlCommandValidator()]);

    internal ICurrentUser Caller { get; } = Substitute.For<ICurrentUser>();
    internal IFileAccessPolicy Ticket { get; } = Substitute.For<IFileAccessPolicy>();
    internal IQuotaService Quota { get; } = Substitute.For<IQuotaService>();
    internal IStorageService Storage { get; } = Substitute.For<IStorageService>();
    internal RequestUploadUrlCommandHandler Handler { get; }
    internal void DeferSave(Task<InterceptionResult<int>> barrier) => _saves.Barrier = barrier;
    internal Task<int> SaveControlAsync(CancellationToken token) => _db.SaveChangesAsync(token);
    internal PresignedUploadUrl Grant { get; } = new(
        new Uri("https://upload.invalid/temporary"),
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["If-None-Match"] = "*",
            ["X-Upload-Mode"] = "create"
        },
        new DateTimeOffset(2099, 1, 2, 3, 4, 5, TimeSpan.Zero));

    internal UploadRequestScope(string selectedTenant = Tenant, IQuotaService? admission = null)
    {
        _db = _store.Open(selectedTenant, _saves);
        Caller.GetTenant().Returns(selectedTenant);
        Caller.GetUserId().Returns(Actor);
        Caller.IsAuthenticated().Returns(true);
        Ticket.OwnerType.Returns("Ticket");
        Ticket.CanAttachAsync(Owner, Actor.ToString("D"), Arg.Any<CancellationToken>()).Returns(true);
        Quota.CheckAsync(selectedTenant, QuotaResource.StorageBytes, Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(QuotaCheckResult.Unlimited(QuotaResource.StorageBytes, 5));
        Storage.GenerateUploadUrlAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long>(),
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(Grant);

        var options = new FilesOptions
        {
            UploadUrlTtlMinutes = LifetimeMinutes,
            Categories =
            {
                ["Document"] = new() { AllowedExtensions = [".PDF"], MaxBytes = DocumentLimit },
                ["Image"] = new() { AllowedExtensions = [".png"], MaxBytes = ImageLimit }
            }
        };
        var policies = new FileAccessPolicyRegistry([new PrivateOwner(Ticket), new DefaultUploaderOnlyPolicy("MyFiles")]);
        Handler = new(_db, Storage, policies, admission ?? Quota, Caller, Options.Create(options));
        Caller.ClearReceivedCalls();
        Ticket.ClearReceivedCalls();
        Quota.ClearReceivedCalls();
        Storage.ClearReceivedCalls();
    }

    internal Task InitializeAsync() => _store.InitializeAsync();

    // Use the production validation stage and the actual handler as its continuation.
    internal Task<PresignedUploadResponse> DispatchAsync(RequestUploadUrlCommand command, CancellationToken token) =>
        _validation.Handle(command, Handler.Handle, token).AsTask();

    internal void NoOwnerDecision()
    {
        Assert.DoesNotContain(Ticket.ReceivedCalls(),
            call => call.GetMethodInfo().Name == nameof(IFileAccessPolicy.CanAttachAsync));
    }

    internal async Task AssertPreviewOnlyAsync(long declared)
    {
        Assert.Single(Quota.ReceivedCalls());
        await Quota.Received(1).CheckAsync(Tenant, QuotaResource.StorageBytes, declared, Stop).ConfigureAwait(true);
    }

    internal async Task AssertNoGrantAsync()
    {
        Assert.Empty(Storage.ReceivedCalls());
        Assert.Empty(_saves.Tokens);
        Assert.Empty(_db.ChangeTracker.Entries());
        foreach (var tenant in new[] { _db.TenantInfo!.Id, OtherTenant })
        {
            using var read = _store.Open(tenant);
            Assert.False(await read.FileAssets.AnyAsync(Stop).ConfigureAwait(true));
        }
    }

    internal async Task AssertBeforePolicyAsync()
    {
        Assert.Empty(Ticket.ReceivedCalls());
        Assert.Empty(Quota.ReceivedCalls());
        await AssertNoGrantAsync().ConfigureAwait(true);
    }

    internal async Task<FileAsset> ReadPendingAsync(PresignedUploadResponse response)
    {
        Assert.NotEqual(Guid.Empty, response.FileAssetId);
        Assert.Equal(Grant.Url, response.UploadUrl);
        Assert.Equal(Grant.RequiredHeaders, response.RequiredHeaders);
        Assert.Equal(Grant.ExpiresAt, response.ExpiresAt);
        Assert.Equal(Stop, Assert.Single(_saves.Tokens));
        Assert.Empty(Assert.Single(_db.ChangeTracker.Entries<FileAsset>()).Entity.DomainEvents);

        using var read = _store.Open(Tenant);
        var file = await read.FileAssets.AsNoTracking().SingleAsync(Stop).ConfigureAwait(true);
        Assert.Equal(response.FileAssetId, file.Id);
        Assert.Equal(FileAssetStatus.PendingUpload, file.Status);
        Assert.Equal(ScanStatus.NotScanned, file.ScanStatus);
        Assert.NotNull(file.UploadDeadline);
        Assert.StartsWith("staging/tenants/acme/pending/", file.StorageKey, StringComparison.Ordinal);
        Assert.EndsWith($"/{file.Id:N}/{file.FileName}", file.StorageKey, StringComparison.Ordinal);
        using var other = _store.Open(OtherTenant);
        Assert.False(await other.FileAssets.AnyAsync(Stop).ConfigureAwait(true));
        return file;
    }

    public void Dispose()
    {
        _db.Dispose();
        _store.Dispose();
    }

    // Model the private-only owner with a concrete policy. Its permission decisions remain observable.
    private sealed class PrivateOwner(IFileAccessPolicy decisions) : IFileAccessPolicy
    {
        public string OwnerType => decisions.OwnerType;
        public bool RequiresPrivateFiles => true;

        public Task<bool> CanAttachAsync(Guid? ownerId, string currentUserId, CancellationToken cancellationToken) =>
            decisions.CanAttachAsync(ownerId, currentUserId, cancellationToken);

        public Task<bool> CanReadAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken) =>
            decisions.CanReadAsync(context, currentUserId, cancellationToken);

        public Task<bool> CanDeleteAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken) =>
            decisions.CanDeleteAsync(context, currentUserId, cancellationToken);
    }

    private sealed class SaveProbe : SaveChangesInterceptor
    {
        internal Task<InterceptionResult<int>>? Barrier { get; set; }
        internal List<CancellationToken> Tokens { get; } = [];

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
            => throw new InvalidOperationException("Unexpected synchronous save.");

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Tokens.Add(cancellationToken);
            return Barrier is null ? ValueTask.FromResult(result) : new ValueTask<InterceptionResult<int>>(Barrier);
        }
    }
}
