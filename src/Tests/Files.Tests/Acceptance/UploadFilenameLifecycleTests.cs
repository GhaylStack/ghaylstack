using System.Net;
using System.Text;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Storage;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Jobs.Cleanup;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using static Files.Tests.Acceptance.UploadFilenameFixture;

namespace Files.Tests.Acceptance;

public sealed class UploadFilenameLifecycleTests
{
    [Theory]
    [InlineData('a', 255)]
    [InlineData('\u0633', 255)]
    [InlineData('a', 256)]
    [InlineData('\u0633', 256)]
    [InlineData('a', 260)]
    [InlineData('\u0633', 260)]
    public async Task PrivateUploadSurvivesScanDownloadMoveAndCleanup(char letter, int units)
    {
        using var f = new UploadFilenameFixture();
        await f.InitializeAsync();
        var name = new string(letter, units - 4) + ".PdF";
        var upload = await f.RequestAsync(name);
        var id = upload.FileAssetId;
        var pending = await f.RowAsync(id);
        AssertLeaf(pending, name);
        if (units == 255)
            Assert.Equal(new string(letter == 'a' ? 'a' : '_', 251) + ".PdF", pending.FileName);
        Assert.Equal(FileAssetStatus.PendingUpload, pending.Status);
        Assert.Equal(ScanStatus.NotScanned, pending.ScanStatus);
        Assert.NotNull(pending.UploadDeadline);
        Assert.True(ManagedUploadKeys.IsPending(pending.StorageKey, Tenant, Maximum));
        Assert.False(await f.Storage.ExistsAsync(pending.StorageKey, Stop));
        await f.Quota.Received(1).CheckAsync(Tenant, QuotaResource.StorageBytes, Body.Length, Stop);
        Assert.Single(f.Quota.ReceivedCalls());

        Assert.Equal(StatusCodes.Status204NoContent, await f.PutAsync(upload, Body));
        Assert.Equal(StatusCodes.Status404NotFound, await f.PutAsync(upload, SecondBody));
        await Assert.ThrowsAsync<NotFoundException>(() => f.IssueAsync(id));
        Assert.Empty(f.Events);
        Assert.Empty(f.Scanner.Keys);

        var dto = await f.CompleteAsync(id);
        Assert.Equal(name, dto.OriginalFileName);
        Assert.Equal(FileAssetStatus.Available, dto.Status);
        Assert.Equal((int)ScanStatus.Clean, dto.ScanStatus);
        Assert.Null(dto.PublicUrl);
        var current = await f.RowAsync(id);
        AssertLeaf(current, name);
        Assert.Equal(pending.FileName, current.FileName);
        Assert.True(ManagedUploadKeys.IsFinal(current.StorageKey, Tenant));
        Assert.StartsWith("private/tenants/acme/myfiles/", current.StorageKey, StringComparison.Ordinal);
        Assert.Null(current.UploadDeadline);
        Assert.Equal(name, (await f.MetadataAsync(id)).OriginalFileName);
        var retry = await Assert.ThrowsAsync<CustomException>(() => f.CompleteAsync(id));
        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        Assert.Equal("Files.AlreadyFinalized", retry.MessageKey);
        var snapshot = Assert.Single(f.Scanner.Keys);
        Assert.True(ManagedUploadKeys.IsSnapshot(snapshot, Tenant));
        Assert.StartsWith($"staging/tenants/{Tenant}/snapshots/{id:N}/", snapshot, StringComparison.Ordinal);
        Assert.Equal(current.FileName, Path.GetFileName(snapshot));
        Assert.False(await f.Storage.ExistsAsync(snapshot, Stop));
        var published = Assert.IsType<FileFinalizedIntegrationEvent>(Assert.Single(f.Events));
        Assert.Equal(id, published.FileAssetId);
        Assert.Equal(Tenant, published.TenantId);
        Assert.Equal(Body.LongLength, published.SizeBytes);
        Assert.Equal((int)FileAssetStatus.Available, published.FinalStatus);

        var original = await f.IssueAsync(id);
        await f.AssertReadAsync(original, Body);
        await f.AssertReadAsync(original, [], OtherTenant);
        var moved = await MoveAndReadAsync(f, current, name, original);
        await CleanAndDeleteAsync(f, pending, moved);
    }

    private static void AssertLeaf(FileAsset row, string original)
    {
        Assert.Equal(original, row.OriginalFileName);
        Assert.Equal("MyFiles", row.OwnerType);
        Assert.Equal(Owner.ToString("D"), row.CreatedByUserId);
        Assert.Equal(Media, row.ContentType);
        Assert.Equal(Body.LongLength, row.SizeBytes);
        Assert.InRange(row.StorageKey.Length, 1, 512);
        Assert.InRange(row.FileName.Length, 4, 255);
        Assert.InRange(Encoding.UTF8.GetByteCount(row.FileName), 4, 255);
        Assert.True(row.FileName.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'));
        Assert.Equal(".PdF", Path.GetExtension(row.FileName));
        Assert.EndsWith($"/{row.Id:N}/{row.FileName}", row.StorageKey, StringComparison.Ordinal);
    }

    private static async Task<FileAsset> MoveAndReadAsync(UploadFilenameFixture f, FileAsset current,
        string name, Uri original)
    {
        var visible = await f.MoveAsync(current.Id, Visibility.Public);
        var moved = await f.RowAsync(current.Id);
        AssertLeaf(moved, name);
        Assert.Equal(name, visible.OriginalFileName);
        Assert.Equal(Visibility.Public, moved.Visibility);
        Assert.Equal("public/" + current.StorageKey["private/".Length..], moved.StorageKey);
        Assert.Equal("/" + moved.StorageKey, visible.PublicUrl);
        Assert.False(await f.Storage.ExistsAsync(current.StorageKey, Stop));
        var change = Assert.Single(f.Events.OfType<FileStorageKeyChangedIntegrationEvent>());
        Assert.Equal(current.StorageKey, change.OldStorageKey);
        Assert.Equal(moved.StorageKey, change.NewStorageKey);
        Assert.Equal(Tenant, change.TenantId);
        Assert.Equal(current.Id, change.FileAssetId);
        await f.AssertReadAsync(original, []);
        var publicAddress = new Uri(new Uri("https://files.example.test"), visible.PublicUrl);
        await f.AssertReadAsync(publicAddress, Body);
        var replacement = await f.IssueAsync(current.Id);
        await f.AssertReadAsync(replacement, Body);

        var hidden = await f.MoveAsync(current.Id, Visibility.Private);
        var restored = await f.RowAsync(current.Id);
        AssertLeaf(restored, name);
        Assert.Null(hidden.PublicUrl);
        Assert.Equal(Visibility.Private, restored.Visibility);
        Assert.Equal(current.StorageKey, restored.StorageKey);
        Assert.False(await f.Storage.ExistsAsync(moved.StorageKey, Stop));
        await f.AssertReadAsync(publicAddress, []);
        await f.AssertReadAsync(replacement, []);
        await f.AssertReadAsync(original, []);
        await f.AssertReadAsync(await f.IssueAsync(current.Id), Body);
        Assert.Single(f.Scanner.Keys);
        return restored;
    }

    private static async Task CleanAndDeleteAsync(UploadFilenameFixture f, FileAsset pending, FileAsset moved)
    {
        var id = moved.Id;
        var receipt = $"staging/tenants/{Tenant}/snapshots/{id:N}/{id:N}/receipt.json";
        Assert.Equal(CleanupResult.Deferred, await f.CleanAsync(moved, deleted: false, days: 0));
        Assert.True(await f.Storage.ExistsAsync(pending.StorageKey, Stop));
        Assert.Equal(CleanupResult.Recovered, await f.CleanAsync(moved, deleted: false, days: 1));
        Assert.False(await f.Storage.ExistsAsync(pending.StorageKey, Stop));
        Assert.True(await f.Storage.ExistsAsync(receipt, Stop));
        Assert.Equal(CleanupResult.Skipped, await f.CleanAsync(moved, deleted: false, days: 1));
        var last = await f.IssueAsync(id);
        await f.AssertReadAsync(last, Body);
        await f.DeleteAsync(id);
        var deleted = Assert.IsType<FileAsset>(await f.IncludingDeletedAsync(id));
        Assert.True(deleted.IsDeleted);
        Assert.NotNull(deleted.DeletedOnUtc);
        await f.AssertReadAsync(last, []);
        await Assert.ThrowsAsync<NotFoundException>(() => f.IssueAsync(id));
        Assert.Equal(CleanupResult.Skipped, await f.CleanAsync(deleted, deleted: true, days: 1));
        Assert.True(await f.Storage.ExistsAsync(moved.StorageKey, Stop));
        await f.Quota.Received(1).RecordAsync(Tenant, QuotaResource.StorageBytes, Body.Length, Arg.Any<CancellationToken>());
        await f.Quota.DidNotReceive().RecordAsync(Tenant, QuotaResource.StorageBytes,
            Arg.Is<long>(amount => amount < 0), Arg.Any<CancellationToken>());

        Assert.Equal(CleanupResult.Removed, await f.CleanAsync(deleted, deleted: true, days: 40));
        Assert.False(await f.Storage.ExistsAsync(moved.StorageKey, Stop));
        Assert.Null(await f.IncludingDeletedAsync(id));
        Assert.Equal(CleanupResult.Skipped, await f.CleanAsync(deleted, deleted: true, days: 40));
        Assert.True(await f.Storage.ExistsAsync(receipt, Stop));
        await f.Quota.Received(1).RecordAsync(Tenant, QuotaResource.StorageBytes, -Body.Length, Arg.Any<CancellationToken>());
        Assert.Collection(f.Quota.ReceivedCalls(),
            call => Assert.Equal("CheckAsync", call.GetMethodInfo().Name),
            call => Assert.Equal("RecordAsync", call.GetMethodInfo().Name),
            call => Assert.Equal("RecordAsync", call.GetMethodInfo().Name));
        Assert.Single(f.Events.OfType<FileFinalizedIntegrationEvent>());
    }
}
