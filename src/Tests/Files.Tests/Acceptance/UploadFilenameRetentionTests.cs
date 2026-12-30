using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Jobs.Cleanup;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using static Files.Tests.Acceptance.UploadFilenameFixture;

namespace Files.Tests.Acceptance;

public sealed class UploadFilenameRetentionTests
{
    [Fact]
    public async Task TwoSubmissionsByOneOwnerKeepIndependentBytesAndCleanupDecisions()
    {
        using var files = new UploadFilenameFixture();
        await files.InitializeAsync();
        var name = new string('\u0633', 256) + ".PdF";
        var first = await files.RequestAsync(name);
        var second = await files.RequestAsync(name);
        Assert.NotEqual(first.FileAssetId, second.FileAssetId);
        var initial = await files.RowAsync(first.FileAssetId);
        var other = await files.RowAsync(second.FileAssetId);
        Assert.NotEqual(initial.StorageKey, other.StorageKey);
        Assert.Equal(StatusCodes.Status204NoContent, await files.PutAsync(first, Body));
        Assert.Equal(StatusCodes.Status204NoContent, await files.PutAsync(second, SecondBody));

        await files.CompleteAsync(first.FileAssetId);
        var published = await files.RowAsync(first.FileAssetId);
        var grant = await files.IssueAsync(published.Id);
        await files.AssertReadAsync(grant, Body);
        Assert.Equal(CleanupResult.Skipped, await files.CleanAsync(initial, deleted: false, days: 1));
        Assert.True(await files.Storage.ExistsAsync(initial.StorageKey, Stop));
        Assert.Equal(CleanupResult.Recovered, await files.CleanAsync(published, deleted: false, days: 1));
        Assert.False(await files.Storage.ExistsAsync(initial.StorageKey, Stop));
        Assert.True(await files.Storage.ExistsAsync(other.StorageKey, Stop));

        files.Scanner.Expected = SecondBody;
        await files.CompleteAsync(second.FileAssetId);
        var next = await files.RowAsync(second.FileAssetId);
        Assert.NotEqual(published.StorageKey, next.StorageKey);
        Assert.Equal(name, (await files.MetadataAsync(published.Id)).OriginalFileName);
        Assert.Equal(name, (await files.MetadataAsync(next.Id)).OriginalFileName);
        var nextGrant = await files.IssueAsync(next.Id);
        await files.AssertReadAsync(nextGrant, SecondBody);
        await files.AssertReadAsync(grant, Body);
        await files.DeleteAsync(published.Id);
        await files.AssertReadAsync(grant, []);
        await files.AssertReadAsync(nextGrant, SecondBody);
        Assert.Collection(files.Events.OfType<FileFinalizedIntegrationEvent>(),
            item => Assert.Equal(published.Id, item.FileAssetId),
            item => Assert.Equal(next.Id, item.FileAssetId));
        await files.Quota.Received(2).RecordAsync(Tenant, QuotaResource.StorageBytes, Body.Length,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AnUnfinishedUploadWaitsForSettlementAndNeverRefundsUnchargedBytes()
    {
        using var files = new UploadFilenameFixture();
        await files.InitializeAsync();
        var upload = await files.RequestAsync(new string('p', 253) + ".PdF");
        var pending = await files.RowAsync(upload.FileAssetId);
        Assert.Equal(StatusCodes.Status204NoContent, await files.PutAsync(upload, Body));
        Assert.Equal(CleanupResult.Skipped, await files.CleanAsync(pending, deleted: false, days: 0));
        Assert.True(await files.Storage.ExistsAsync(pending.StorageKey, Stop));
        Assert.Equal(CleanupResult.Removed, await files.CleanAsync(pending, deleted: false, days: 1));
        Assert.Null(await files.IncludingDeletedAsync(pending.Id));
        Assert.False(await files.Storage.ExistsAsync(pending.StorageKey, Stop));
        Assert.Equal(CleanupResult.Skipped, await files.CleanAsync(pending, deleted: false, days: 1));
        Assert.Empty(files.Scanner.Keys);
        Assert.Empty(files.Events);
        Assert.Single(files.Quota.ReceivedCalls());
        await files.Quota.Received(1).CheckAsync(Tenant, QuotaResource.StorageBytes, Body.Length, Stop);
    }
}
