using System.Net;
using Asp.Versioning;
using FluentValidation;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Modules.Files;
using GhaylStack.Modules.Files.Contracts.Authorization;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Localization;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using static Files.Tests.Acceptance.UploadRequestScope;

namespace Files.Tests.Acceptance;

public sealed class RequestUploadUrlAccessTests
{
    [Fact]
    public async Task VersionedPostDeclaresAuthenticationAndOnlyTheUploadPermission()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.Sources.Clear();
        builder.Services.AddApiVersioning();
        builder.Services.Configure<FilesOptions>(options => options.UploadUrlTtlMinutes = LifetimeMinutes);
        builder.Services.AddSingleton<IMediator>(_ => throw new InvalidOperationException("Unexpected dispatch."));
        await using var app = builder.Build();
        IEndpointRouteBuilder endpoints = app;
        new FilesModule().MapEndpoints(endpoints);

        var route = Assert.Single(endpoints.DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>(),
            candidate => candidate.RoutePattern.RawText?.TrimStart('/') == "api/v{version:apiVersion}/files/upload-url");
        var metadata = route.Metadata;
        Assert.True(metadata.GetRequiredMetadata<ApiVersionMetadata>().IsMappedTo(new ApiVersion(1, 0)));
        Assert.Equal(HttpMethods.Post, Assert.Single(metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods));
        Assert.NotNull(metadata.GetMetadata<IAuthorizeData>());
        Assert.Null(metadata.GetMetadata<IAllowAnonymous>());
        var permission = Assert.Single(metadata.GetOrderedMetadata<IRequiredPermissionMetadata>());
        Assert.Equal("Permissions.Files.Upload", FilesPermissions.Upload);
        Assert.Equal(FilesPermissions.Upload, Assert.Single(permission.RequiredPermissions));
        Assert.Equal(TimeSpan.FromMinutes(LifetimeMinutes), metadata.GetRequiredMetadata<IdempotentEndpointMetadata>().Ttl);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("ACME")]
    [InlineData(OtherTenant)]
    public async Task MissingOrMismatchedTenantPrecedesActorAndCategory(string? claimed)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        scope.Caller.GetTenant().Returns(claimed);
        scope.Caller.IsAuthenticated().Returns(false);
        var error = await Assert.ThrowsAsync<UnauthorizedException>(() =>
            scope.DispatchAsync(Sample with { Category = "Unknown" }, Stop));
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Equal("Error.InvalidTenant", error.MessageKey);
        await scope.AssertBeforePolicyAsync();
    }

    [Theory]
    [InlineData("east.")]
    [InlineData("east west")]
    public async Task MatchingTenantStillRequiresAValidStorageSegment(string tenant)
    {
        using var scope = new UploadRequestScope(tenant);
        await scope.InitializeAsync();
        var error = await Assert.ThrowsAsync<UnauthorizedException>(() => scope.DispatchAsync(Sample, Stop));
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Equal("Error.InvalidTenant", error.MessageKey);
        await scope.AssertBeforePolicyAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ActorNeedsAuthenticationAndANonemptyIdBeforeReadingCategory(bool authenticated)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        scope.Caller.IsAuthenticated().Returns(authenticated);
        scope.Caller.GetUserId().Returns(authenticated ? Guid.Empty : Actor);
        var error = await Assert.ThrowsAsync<UnauthorizedException>(() =>
            scope.DispatchAsync(Sample with { Category = "Unknown" }, Stop));
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Equal("Error.NoCurrentUser", error.MessageKey);
        await scope.AssertBeforePolicyAsync();
    }

    [Fact]
    public async Task UnregisteredOwnerCannotFallBackToThePersonalFilePolicy()
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with { OwnerType = "Unregistered" };
        var error = await Assert.ThrowsAsync<ForbiddenException>(() => scope.DispatchAsync(request, Stop));
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal("Files.NoPolicyForOwnerType", error.MessageKey);
        Assert.Equal(request.OwnerType, Assert.Single(error.MessageArgs));
        await scope.AssertBeforePolicyAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AttachmentDecisionIsScopedToTheRequestedOwnerAndCurrentActor(bool missing)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with { OwnerId = missing ? null : Actor };
        var error = await Assert.ThrowsAsync<ForbiddenException>(() => scope.DispatchAsync(request, Stop));
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal("Files.NotAllowedToAttach", error.MessageKey);
        await scope.Ticket.Received(1).CanAttachAsync(request.OwnerId, Actor.ToString("D"), Stop);
        Assert.Empty(scope.Quota.ReceivedCalls());
        await scope.AssertNoGrantAsync();
    }

    [Fact]
    public async Task PrivateOwnerCannotBePublishedEvenWhenAttachmentWouldSucceed()
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var error = await Assert.ThrowsAsync<ForbiddenException>(() =>
            scope.DispatchAsync(Sample with { Visibility = Visibility.Public }, Stop));
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal("Files.NotAllowedToAttach", error.MessageKey);
        scope.NoOwnerDecision();
        Assert.Empty(scope.Quota.ReceivedCalls());
        await scope.AssertNoGrantAsync();
    }

    [Fact]
    public async Task UndefinedVisibilityFailsValidationAndIsAlsoRefusedByDirectDispatch()
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with { Visibility = (Visibility)2 };
        var invalid = await Assert.ThrowsAsync<ValidationException>(() => scope.DispatchAsync(request, Stop));
        Assert.Equal("Visibility", Assert.Single(invalid.Errors).PropertyName);
        Assert.Empty(scope.Caller.ReceivedCalls());
        await scope.AssertBeforePolicyAsync();

        var denied = await Assert.ThrowsAsync<ForbiddenException>(() => scope.Handler.Handle(request, Stop).AsTask());
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal("Files.NotAllowedToAttach", denied.MessageKey);
        scope.NoOwnerDecision();
        Assert.Empty(scope.Quota.ReceivedCalls());
        await scope.AssertNoGrantAsync();
    }

    [Fact]
    public async Task CapacityRefusalReportsThePreChargeSnapshotAndNeverSigns()
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        scope.Quota.CheckAsync(Tenant, QuotaResource.StorageBytes, Sample.SizeBytes, Stop)
            .Returns(new QuotaCheckResult(false, QuotaResource.StorageBytes, 88, 100, null));
        var error = await Assert.ThrowsAsync<CustomException>(() => scope.DispatchAsync(Sample, Stop));
        Assert.Equal(HttpStatusCode.InsufficientStorage, error.StatusCode);
        Assert.Equal("Files.StorageQuotaExceeded", error.MessageKey);
        Assert.Equal(typeof(FilesResources), error.ResourceSource);
        Assert.Equal(new object[] { 88L, 100L }, error.MessageArgs);
        await scope.Ticket.Received(1).CanAttachAsync(Owner, Actor.ToString("D"), Stop);
        await scope.AssertPreviewOnlyAsync(Sample.SizeBytes);
        await scope.AssertNoGrantAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IdentityIsRecheckedAfterCapacityApprovalAndBeforeSigning(bool changeTenant)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        scope.Quota.CheckAsync(Tenant, QuotaResource.StorageBytes, Sample.SizeBytes, Stop).Returns(_ =>
        {
            if (changeTenant)
                scope.Caller.GetTenant().Returns(OtherTenant);
            else
                scope.Caller.GetUserId().Returns(Owner);
            return QuotaCheckResult.Unlimited(QuotaResource.StorageBytes, 5);
        });

        if (changeTenant)
        {
            var failure = await Assert.ThrowsAsync<UnauthorizedException>(() => scope.DispatchAsync(Sample, Stop));
            Assert.Equal(HttpStatusCode.Unauthorized, failure.StatusCode);
            Assert.Equal("Error.InvalidTenant", failure.MessageKey);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<ForbiddenException>(() => scope.DispatchAsync(Sample, Stop));
            Assert.Equal(HttpStatusCode.Forbidden, failure.StatusCode);
            Assert.Equal("Error.ForbiddenAccess", failure.MessageKey);
        }

        await scope.Ticket.Received(1).CanAttachAsync(Owner, Actor.ToString("D"), Stop);
        await scope.AssertPreviewOnlyAsync(Sample.SizeBytes);
        await scope.AssertNoGrantAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationPrecedesInvalidMetadataAndIdentityLookup(bool throughValidation)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var cancelled = new CancellationToken(canceled: true);
        var request = Sample with { FileName = "", SizeBytes = 0 };
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => throughValidation
            ? scope.DispatchAsync(request, cancelled)
            : scope.Handler.Handle(request, cancelled).AsTask());
        Assert.Equal(cancelled, error.CancellationToken);
        Assert.Empty(scope.Caller.ReceivedCalls());
        await scope.AssertBeforePolicyAsync();
    }

    [Fact]
    public async Task CancellationAtTheOwnerDecisionCannotReachCapacityOrSigning()
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        scope.Ticket.CanAttachAsync(Owner, Actor.ToString("D"), source.Token).Returns(async _ =>
        {
            await source.CancelAsync();
            return await Task.FromCanceled<bool>(source.Token);
        });
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scope.DispatchAsync(Sample, source.Token));
        Assert.Equal(source.Token, error.CancellationToken);
        await scope.Ticket.Received(1).CanAttachAsync(Owner, Actor.ToString("D"), source.Token);
        Assert.Empty(scope.Quota.ReceivedCalls());
        await scope.AssertNoGrantAsync();
    }
}
