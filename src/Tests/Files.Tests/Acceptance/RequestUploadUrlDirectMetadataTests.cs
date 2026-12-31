using System.Net;
using Files.Tests.Services;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Features.v1.RequestUploadUrl;
using GhaylStack.Modules.Files.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NSubstitute;
using static Files.Tests.Acceptance.UploadRequestScope;

namespace Files.Tests.Acceptance;

public sealed class RequestUploadUrlDirectMetadataTests
{
    [Theory]
    [InlineData(null, "text/plain")]
    [InlineData("", "text/plain")]
    [InlineData(" \t\u2003", "text/plain")]
    [InlineData("Ticket", null)]
    [InlineData("Ticket", "")]
    public Task MissingOwnerOrClaimedTypeStopsBeforePolicyLookup(string? owner, string? claimed) =>
        AssertInvalidMetadataAsync(owner, claimed);

    [Theory]
    [InlineData(65, 128)]
    [InlineData(64, 129)]
    public Task OneExtraUnitInEitherLabelStopsBeforePolicyLookup(int ownerUnits, int mediaUnits) =>
        AssertInvalidMetadataAsync(new string('o', ownerUnits), new string('m', mediaUnits));

    private static async Task AssertInvalidMetadataAsync(string? owner, string? claimed)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync().ConfigureAwait(true);
        var request = Sample with { OwnerType = owner!, ContentType = claimed! };
        var error = await Assert.ThrowsAsync<CustomException>(() => scope.Handler.Handle(request, Stop).AsTask())
            .ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal("Invalid upload metadata.", error.Message);
        Assert.Null(error.MessageKey);
        Assert.Null(error.ResourceSource);
        Assert.Empty(error.MessageArgs);
        Assert.Empty(error.ErrorMessages);
        await scope.AssertBeforePolicyAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task MaximumFilenameMediaLabelAndDeclaredSizeAllowAnAuthorizedAttachment()
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with
        {
            FileName = new string('a', 256) + ".PdF",
            ContentType = new string('m', 128),
            SizeBytes = DocumentLimit
        };
        var grant = await scope.Handler.Handle(request, Stop);
        var row = await scope.ReadPendingAsync(grant);

        Assert.Equal(request.FileName, row.OriginalFileName);
        Assert.Equal(DocumentLimit, row.SizeBytes);
        Assert.Equal("application/pdf", row.ContentType);
        await scope.Ticket.Received(1).CanAttachAsync(Owner, Actor.ToString("D"), Stop);
        await scope.AssertPreviewOnlyAsync(DocumentLimit);
        Assert.Single(scope.Storage.ReceivedCalls());
        await scope.Storage.Received(1).GenerateUploadUrlAsync(row.StorageKey, "application/pdf", DocumentLimit,
            TimeSpan.FromMinutes(LifetimeMinutes), Stop);
    }

    [Theory]
    [InlineData(false, Visibility.Public, "Files.NoPolicyForOwnerType")]
    [InlineData(true, Visibility.Public, "Files.NotAllowedToAttach")]
    [InlineData(true, Visibility.Private, "Error.ForbiddenAccess")]
    public async Task MaximumOwnerLengthReachesPolicyVisibilityAndStorageChecks(
        bool registered, Visibility visibility, string expectedKey)
    {
        using var store = new RelocationFixture();
        await store.InitializeAsync();
        using var db = store.Open(Tenant);
        var saves = 0;
        db.SavingChanges += (_, _) => saves++;
        var caller = Substitute.For<ICurrentUser>();
        caller.GetTenant().Returns(Tenant);
        caller.GetUserId().Returns(Actor);
        caller.IsAuthenticated().Returns(true);
        var storage = Substitute.For<IStorageService>();
        var quota = Substitute.For<IQuotaService>();
        quota.CheckAsync(Tenant, QuotaResource.StorageBytes, Sample.SizeBytes, Stop)
            .Returns(QuotaCheckResult.Unlimited(QuotaResource.StorageBytes, 5));
        var policy = new CustomOwner();
        var policies = new FileAccessPolicyRegistry([policy]);
        var options = Options.Create(new FilesOptions
        {
            Categories = { ["Document"] = new() { MaxBytes = DocumentLimit, AllowedExtensions = [".pdf"] } }
        });
        var handler = new RequestUploadUrlCommandHandler(db, storage, policies, quota, caller, options);
        var request = Sample with
        {
            OwnerType = new string(registered ? 'O' : 'X', 64),
            ContentType = new string('m', 128),
            Visibility = visibility
        };

        var error = await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(request, Stop).AsTask());
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal(expectedKey, error.MessageKey);
        if (!registered)
            Assert.Equal(request.OwnerType, Assert.Single(error.MessageArgs));
        else
            Assert.Empty(error.MessageArgs);

        if (registered && visibility == Visibility.Private)
        {
            var call = Assert.Single(policy.Attachments);
            Assert.Equal(Owner, call.OwnerId);
            Assert.Equal(Actor.ToString("D"), call.User);
            Assert.Equal(Stop, call.Token);
            Assert.Single(quota.ReceivedCalls());
            await quota.Received(1).CheckAsync(Tenant, QuotaResource.StorageBytes, request.SizeBytes, Stop);
        }
        else
        {
            Assert.Empty(policy.Attachments);
            Assert.Empty(quota.ReceivedCalls());
        }

        Assert.Empty(storage.ReceivedCalls());
        Assert.Equal(0, saves);
        Assert.Empty(db.ChangeTracker.Entries());
        foreach (var tenant in new[] { Tenant, OtherTenant })
        {
            using var read = store.Open(tenant);
            Assert.False(await read.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete]).AnyAsync(Stop));
        }
    }

    private sealed class CustomOwner : IFileAccessPolicy
    {
        public string OwnerType { get; } = new('o', 64);
        public bool RequiresPrivateFiles => false;
        internal List<(Guid? OwnerId, string User, CancellationToken Token)> Attachments { get; } = [];

        public Task<bool> CanAttachAsync(Guid? ownerId, string currentUserId, CancellationToken cancellationToken)
        {
            Attachments.Add((ownerId, currentUserId, cancellationToken));
            return Task.FromResult(ownerId == Owner && currentUserId == Actor.ToString("D"));
        }

        public Task<bool> CanReadAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Unexpected read decision.");

        public Task<bool> CanDeleteAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken)
            => throw new InvalidOperationException("Unexpected delete decision.");
    }
}
