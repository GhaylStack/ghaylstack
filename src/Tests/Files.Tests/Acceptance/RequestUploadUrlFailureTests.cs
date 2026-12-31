using System.Net;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Localization;
using NSubstitute;
using static Files.Tests.Acceptance.UploadRequestScope;

namespace Files.Tests.Acceptance;

public sealed class RequestUploadUrlFailureTests
{
    [Fact]
    public async Task NullCommandPrecedesCancellationAndIdentityLookup()
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var canceled = new CancellationToken(canceled: true);
        var result = scope.Handler.Handle(null!, canceled).AsTask();
        await Assert.ThrowsAsync<ArgumentNullException>("cmd", () => result);
        Assert.Empty(scope.Caller.ReceivedCalls());
        await scope.AssertBeforePolicyAsync();
    }

    [Theory]
    [InlineData(null, "Unknown category ''.", "Files.UnknownCategory")]
    [InlineData("dOcUmEnT", "Extension '' not allowed for category 'dOcUmEnT'.", "Files.ExtensionNotAllowed")]
    public async Task DirectNullInputsReportCategoryThenExtensionBeforeOtherErrors(
        string? category, string message, string key)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with { Category = category!, FileName = null!, SizeBytes = long.MaxValue };
        var error = await Assert.ThrowsAsync<CustomException>(() => scope.Handler.Handle(request, Stop).AsTask());
        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal(message, error.Message);
        Assert.Equal(key, error.MessageKey);
        Assert.Equal(typeof(FilesResources), error.ResourceSource);
        if (category is null)
            Assert.Null(Assert.Single(error.MessageArgs));
        else
            Assert.Equal(new object[] { string.Empty, category }, error.MessageArgs);
        Assert.Empty(error.ErrorMessages);
        Assert.Null(error.InnerException);
        await scope.AssertBeforePolicyAsync();
    }

    [Fact]
    public async Task DirectMissingPolicyPrecedesUndefinedVisibility()
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with { OwnerType = "Unregistered", Visibility = (Visibility)99 };
        var error = await Assert.ThrowsAsync<ForbiddenException>(() => scope.Handler.Handle(request, Stop).AsTask());
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal("No file access policy registered for owner type 'Unregistered'.", error.Message);
        Assert.Equal("Files.NoPolicyForOwnerType", error.MessageKey);
        Assert.Equal(request.OwnerType, Assert.Single(error.MessageArgs));
        await scope.AssertBeforePolicyAsync();
    }

    [Fact]
    public async Task APolicyThatNoLongerRepresentsTheRegisteredOwnerCannotAuthorizeAnUpload()
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        scope.Ticket.OwnerType.Returns("DifferentOwner");

        var error = await Assert.ThrowsAsync<ForbiddenException>(() => scope.DispatchAsync(Sample, Stop));
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal("Files.NotAllowedToAttach", error.MessageKey);
        scope.NoOwnerDecision();
        Assert.Empty(scope.Quota.ReceivedCalls());
        await scope.AssertNoGrantAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AttachmentAndCapacityRefusalsPrecedeUnsafeOverflowName(bool mayAttach)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with { FileName = "draft:" + new string('a', 250) + ".PdF" };
        scope.Ticket.CanAttachAsync(Owner, Actor.ToString("D"), Stop).Returns(mayAttach);
        scope.Quota.CheckAsync(Tenant, QuotaResource.StorageBytes, request.SizeBytes, Stop)
            .Returns(new QuotaCheckResult(false, QuotaResource.StorageBytes, 88, 100, null));

        if (mayAttach)
        {
            var error = await Assert.ThrowsAsync<CustomException>(() => scope.DispatchAsync(request, Stop));
            Assert.Equal(HttpStatusCode.InsufficientStorage, error.StatusCode);
            Assert.Equal("Files.StorageQuotaExceeded", error.MessageKey);
            await scope.AssertPreviewOnlyAsync(request.SizeBytes);
        }
        else
        {
            var error = await Assert.ThrowsAsync<ForbiddenException>(() => scope.DispatchAsync(request, Stop));
            Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
            Assert.Equal("Files.NotAllowedToAttach", error.MessageKey);
            Assert.Empty(scope.Quota.ReceivedCalls());
        }

        await scope.Ticket.Received(1).CanAttachAsync(Owner, Actor.ToString("D"), Stop);
        await scope.AssertNoGrantAsync();
    }

    [Fact]
    public async Task UnsafeNamePrecedesRevalidationOfAChangedTenant()
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with { FileName = "draft:" + new string('a', 250) + ".PdF" };
        scope.Quota.CheckAsync(Tenant, QuotaResource.StorageBytes, request.SizeBytes, Stop).Returns(_ =>
        {
            scope.Caller.GetTenant().Returns(OtherTenant);
            return QuotaCheckResult.Unlimited(QuotaResource.StorageBytes, 5);
        });

        var error = await Assert.ThrowsAsync<ForbiddenException>(() => scope.DispatchAsync(request, Stop));
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal("Error.ForbiddenAccess", error.MessageKey);
        await scope.Ticket.Received(1).CanAttachAsync(Owner, Actor.ToString("D"), Stop);
        await scope.AssertPreviewOnlyAsync(request.SizeBytes);
        await scope.AssertNoGrantAsync();
    }

    [Theory]
    [InlineData(false, true, "Error.NoCurrentUser")]
    [InlineData(false, false, "Error.NoCurrentUser")]
    [InlineData(true, false, "Error.InvalidTenant")]
    public async Task LostIdentityAfterApprovalStillChecksTenantBeforeActor(
        bool tenantChanged, bool authenticated, string key)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        scope.Quota.CheckAsync(Tenant, QuotaResource.StorageBytes, Sample.SizeBytes, Stop).Returns(_ =>
        {
            if (tenantChanged)
                scope.Caller.GetTenant().Returns(OtherTenant);
            if (authenticated)
                scope.Caller.GetUserId().Returns(Guid.Empty);
            else
                scope.Caller.IsAuthenticated().Returns(false);
            return QuotaCheckResult.Unlimited(QuotaResource.StorageBytes, 5);
        });

        var error = await Assert.ThrowsAsync<UnauthorizedException>(() => scope.DispatchAsync(Sample, Stop));
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Equal(key, error.MessageKey);
        scope.Caller.Received(tenantChanged ? 1 : 2).GetUserId();
        await scope.Ticket.Received(1).CanAttachAsync(Owner, Actor.ToString("D"), Stop);
        await scope.AssertPreviewOnlyAsync(Sample.SizeBytes);
        await scope.AssertNoGrantAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OwnerAndCapacityFaultsPropagateWithoutRetryOrSigning(bool ownerFault)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var failure = new InvalidOperationException("Decision unavailable.");
        if (ownerFault)
            scope.Ticket.CanAttachAsync(Owner, Actor.ToString("D"), Stop).Returns(_ => Task.FromException<bool>(failure));
        else
            SetPreview(scope.Quota.CheckAsync(Tenant, QuotaResource.StorageBytes, Sample.SizeBytes, Stop),
                () => ValueTask.FromException<QuotaCheckResult>(failure));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => scope.DispatchAsync(Sample, Stop));
        Assert.Same(failure, error);
        await scope.Ticket.Received(1).CanAttachAsync(Owner, Actor.ToString("D"), Stop);
        if (ownerFault)
            Assert.Empty(scope.Quota.ReceivedCalls());
        else
            await scope.AssertPreviewOnlyAsync(Sample.SizeBytes);
        await scope.AssertNoGrantAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CapacityCanSignalCancellationOrReturnARefusalDespiteCancellation(bool refused)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        SetPreview(scope.Quota.CheckAsync(Tenant, QuotaResource.StorageBytes, Sample.SizeBytes, source.Token),
            async () =>
            {
                await source.CancelAsync();
                scope.Caller.GetTenant().Returns(OtherTenant);
                if (!refused)
                    source.Token.ThrowIfCancellationRequested();
                return new QuotaCheckResult(false, QuotaResource.StorageBytes, 3, 100, null);
            });

        if (refused)
        {
            var error = await Assert.ThrowsAsync<CustomException>(() => scope.DispatchAsync(Sample, source.Token));
            Assert.Equal(HttpStatusCode.InsufficientStorage, error.StatusCode);
            Assert.Equal("Files.StorageQuotaExceeded", error.MessageKey);
            Assert.Equal(new object[] { 3L, 100L }, error.MessageArgs);
        }
        else
        {
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                scope.DispatchAsync(Sample, source.Token));
            Assert.Equal(source.Token, error.CancellationToken);
        }

        Assert.True(source.IsCancellationRequested);
        await scope.Ticket.Received(1).CanAttachAsync(Owner, Actor.ToString("D"), source.Token);
        Assert.Single(scope.Quota.ReceivedCalls());
        await scope.Quota.Received(1).CheckAsync(Tenant, QuotaResource.StorageBytes, Sample.SizeBytes, source.Token);
        await scope.AssertNoGrantAsync();
    }

    // Configure the call once. Each invocation receives its own completion.
    private static void SetPreview(ValueTask<QuotaCheckResult> call, Func<ValueTask<QuotaCheckResult>> respond)
        => call.Returns(_ => respond());
}
