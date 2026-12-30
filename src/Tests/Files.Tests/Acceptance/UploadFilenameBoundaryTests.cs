using System.Net;
using FluentValidation;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Jobs.Cleanup;
using GhaylStack.Modules.Files.Services.Delivery;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using static Files.Tests.Acceptance.UploadFilenameFixture;

namespace Files.Tests.Acceptance;

public sealed class UploadFilenameBoundaryTests
{
    [Theory]
    [InlineData('a')]
    [InlineData('\u0633')]
    public async Task ValidatorAndDirectHandlerBothReject261UnitsBeforeQuota(char letter)
    {
        using var f = new UploadFilenameFixture();
        await f.InitializeAsync();
        var name = new string(letter, 257) + ".PdF";
        Assert.Equal(261, name.Length);
        var signer = Substitute.For<IStorageService>();
        var error = await Assert.ThrowsAsync<ValidationException>(() => f.RequestAsync(name, signer: signer));
        var failure = Assert.Single(error.Errors);
        Assert.Equal("FileName", failure.PropertyName);
        Assert.Equal("MaximumLengthValidator", failure.ErrorCode);
        var direct = await Assert.ThrowsAsync<CustomException>(() => f.RequestAsync(name, validate: false, signer: signer));
        Assert.Equal(HttpStatusCode.BadRequest, direct.StatusCode);
        Assert.Empty(signer.ReceivedCalls());
        await f.AssertEmptyAsync();
    }

    [Fact]
    public void RawStorageReferencesStillRejectALeafOver255()
    {
        const string parent = "private/tenants/acme/myfiles/2024/09/2100000000004000a000000000000001/";
        var valid = parent + new string('b', 251) + ".PdF";
        var oversized = parent + new string('b', 252) + ".PdF";
        Assert.NotNull(ManagedFilePath.ForGrant(valid));
        Assert.True(ManagedUploadKeys.IsFinal(valid, Tenant));
        Assert.Null(ManagedFilePath.ForGrant(oversized));
        Assert.False(ManagedUploadKeys.IsFinal(oversized, Tenant));
    }

    [Fact]
    public async Task Historical255UnitKeyRemainsReadableWithoutRewritingExistingMetadata()
    {
        using var f = new UploadFilenameFixture();
        await f.InitializeAsync();
        var historical = await f.SeedHistoricalAsync();
        Assert.Equal(255, historical.FileName.Length);
        var original = await f.IssueAsync(historical.Id);
        await f.AssertReadAsync(original, Body);
        var row = await f.RowAsync(historical.Id);
        Assert.Equal(historical.StorageKey, row.StorageKey);
        Assert.Equal(historical.OriginalFileName, (await f.MetadataAsync(row.Id)).OriginalFileName);
        Assert.Empty(f.Events);
        Assert.Empty(f.Scanner.Keys);

        // Without historical writer evidence, relocation must rescan and retain the old object.
        var moved = await f.MoveAsync(row.Id, Visibility.Public);
        Assert.Equal(historical.OriginalFileName, moved.OriginalFileName);
        var current = await f.RowAsync(row.Id);
        Assert.NotEqual(historical.StorageKey, current.StorageKey);
        Assert.Equal(".PdF", Path.GetExtension(current.FileName));
        Assert.True(ManagedUploadKeys.IsFinal(current.StorageKey, Tenant));
        Assert.Single(f.Scanner.Keys);
        Assert.True(await f.Storage.ExistsAsync(historical.StorageKey, Stop));
        await f.AssertReadAsync(original, []);
        await f.AssertReadAsync(await f.IssueAsync(row.Id), Body);
        Assert.Empty(f.Quota.ReceivedCalls());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PrivateFilesWithOverlappingNamesStayBoundToTenantAndUploader(bool foreign)
    {
        using var f = new UploadFilenameFixture();
        await f.InitializeAsync();
        var firstName = new string('\u0633', 256) + ".PdF";
        // The same number of different Arabic letters also maps to underscores.
        var secondName = foreign ? firstName : new string('\u0634', 256) + ".PdF";
        var tenant = foreign ? OtherTenant : Tenant;
        var user = foreign ? Owner : Peer;
        var first = await f.RequestAsync(firstName);
        Assert.Equal(StatusCodes.Status204NoContent, await f.PutAsync(first, Body));
        f.Select(tenant, user);
        if (foreign)
            await Assert.ThrowsAsync<NotFoundException>(() => f.CompleteAsync(first.FileAssetId));
        else
            await Assert.ThrowsAsync<ForbiddenException>(() => f.CompleteAsync(first.FileAssetId));
        Assert.Empty(f.Scanner.Keys);
        Assert.Empty(f.Events);
        f.Select(Tenant, Owner);
        await f.CompleteAsync(first.FileAssetId);
        var firstTicket = await f.IssueAsync(first.FileAssetId);
        var a = await f.RowAsync(first.FileAssetId);
        f.Select(tenant, user);
        var second = await f.RequestAsync(secondName);
        Assert.NotEqual(first.FileAssetId, second.FileAssetId);
        Assert.Equal(StatusCodes.Status204NoContent, await f.PutAsync(second, SecondBody));
        f.Scanner.Expected = SecondBody;
        await f.CompleteAsync(second.FileAssetId);
        var b = await f.RowAsync(second.FileAssetId);
        Assert.NotEqual(a.StorageKey, b.StorageKey);
        Assert.Equal(user.ToString("D"), b.CreatedByUserId);
        Assert.Equal(secondName, (await f.MetadataAsync(b.Id)).OriginalFileName);
        await f.AssertReadAsync(await f.IssueAsync(b.Id), SecondBody);
        await DenyPrivateAccessAsync(f, a.Id, foreign);
        if (foreign)
            Assert.Null(await f.IncludingDeletedAsync(a.Id));

        f.Select(Tenant, Owner);
        await DenyPrivateAccessAsync(f, b.Id, foreign);
        Assert.Equal(firstName, (await f.MetadataAsync(a.Id)).OriginalFileName);
        await f.AssertReadAsync(firstTicket, Body);
        Assert.Collection(f.Events,
            item => AssertPublished(item, Tenant, a.Id),
            item => AssertPublished(item, tenant, b.Id));

        // Cleaning one settled PUT must not retire the other file or its pending bytes.
        Assert.Equal(CleanupResult.Recovered, await f.CleanAsync(a, deleted: false, days: 1));
        f.Select(tenant, user);
        Assert.True(await f.Storage.ExistsAsync((await f.RowAsync(b.Id)).StorageKey, Stop));
        await f.AssertReadAsync(await f.IssueAsync(b.Id), SecondBody);
        Assert.Equal(CleanupResult.Recovered, await f.CleanAsync(b, deleted: false, days: 1));
    }

    private static async Task DenyPrivateAccessAsync(UploadFilenameFixture f, Guid id, bool foreign)
    {
        await Assert.ThrowsAsync<NotFoundException>(() => f.MetadataAsync(id));
        await Assert.ThrowsAsync<NotFoundException>(() => f.IssueAsync(id));
        if (foreign)
        {
            await Assert.ThrowsAsync<NotFoundException>(() => f.MoveAsync(id, Visibility.Public));
            await Assert.ThrowsAsync<NotFoundException>(() => f.DeleteAsync(id));
        }
        else
        {
            await Assert.ThrowsAsync<ForbiddenException>(() => f.MoveAsync(id, Visibility.Public));
            await Assert.ThrowsAsync<ForbiddenException>(() => f.DeleteAsync(id));
        }
    }

    private static void AssertPublished(object item, string tenant, Guid id)
    {
        var publication = Assert.IsType<FileFinalizedIntegrationEvent>(item);
        Assert.Equal(tenant, publication.TenantId);
        Assert.Equal(id, publication.FileAssetId);
    }

    [Fact]
    public async Task FailedScanCanBeRetriedOnceWithoutASecondPutOrCharge()
    {
        using var f = new UploadFilenameFixture();
        await f.InitializeAsync();
        var name = new string('x', 251) + ".exe.PdF";
        var upload = await f.RequestAsync(name);
        var id = upload.FileAssetId;
        var pending = await f.RowAsync(id);
        Assert.Equal(StatusCodes.Status204NoContent, await f.PutAsync(upload, Body));
        f.Scanner.Verdict = ScanStatus.ScanFailed;
        var error = await Assert.ThrowsAsync<CustomException>(() => f.CompleteAsync(id));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
        Assert.Empty(f.Events);
        Assert.Single(f.Quota.ReceivedCalls());
        Assert.Equal(FileAssetStatus.PendingUpload, (await f.RowAsync(id)).Status);
        Assert.True(await f.Storage.ExistsAsync(pending.StorageKey, Stop));
        var failed = Assert.Single(f.Scanner.Keys);
        Assert.False(await f.Storage.ExistsAsync(failed, Stop));
        await Assert.ThrowsAsync<NotFoundException>(() => f.IssueAsync(id));

        f.Scanner.Verdict = ScanStatus.Clean;
        var completed = await f.CompleteAsync(id);
        Assert.Equal(name, completed.OriginalFileName);
        Assert.Equal(Media, completed.ContentType);
        Assert.Collection(f.Scanner.Keys, key => Assert.Equal(failed, key), key => Assert.NotEqual(failed, key));
        AssertPublished(Assert.Single(f.Events), Tenant, id);
        await f.Quota.Received(1).RecordAsync(Tenant, QuotaResource.StorageBytes, Body.Length, Arg.Any<CancellationToken>());
        await f.AssertReadAsync(await f.IssueAsync(id), Body);
    }

    [Fact]
    public async Task ALongNameCannotMakeAnInfectedUploadReadable()
    {
        using var f = new UploadFilenameFixture();
        await f.InitializeAsync();
        var name = new string('\u0633', 256) + ".PdF";
        var upload = await f.RequestAsync(name);
        Assert.Equal(StatusCodes.Status204NoContent, await f.PutAsync(upload, Body));
        f.Scanner.Verdict = ScanStatus.Infected;
        var completed = await f.CompleteAsync(upload.FileAssetId);
        Assert.Equal(FileAssetStatus.Quarantined, completed.Status);
        Assert.Equal((int)ScanStatus.Infected, completed.ScanStatus);
        Assert.Equal(name, completed.OriginalFileName);
        Assert.Null(completed.PublicUrl);
        var row = await f.RowAsync(completed.Id);
        Assert.StartsWith("private/tenants/acme/", row.StorageKey, StringComparison.Ordinal);
        Assert.Single(f.Scanner.Keys);
        await Assert.ThrowsAsync<NotFoundException>(() => f.IssueAsync(row.Id));
        Assert.Equal(CleanupResult.Recovered, await f.CleanAsync(row, deleted: false, days: 1));
        Assert.True(await f.Storage.ExistsAsync(row.StorageKey, Stop));
    }
}
