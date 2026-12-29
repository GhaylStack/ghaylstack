using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.S3;
using GhaylStack.Framework.Storage.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace GhaylStack.Framework.Tests.Storage;

public sealed class QuotaBoundaryTests
{
    private const QuotaResource Bytes = QuotaResource.StorageBytes;
    private const string Tenant = "alpha";
    private const string Owned = "private/tenants/alpha/report.jpg";
    private const string Other = "private/tenants/beta/report.jpg";
    private static CancellationToken Stop => TestContext.Current.CancellationToken;
    private static QuotaCheckResult Allowed => new(true, Bytes, 4, 100, null);

    [Fact]
    public async Task DenialReturnsLocalized507WithoutTouchingObjects()
    {
        var quotas = Substitute.For<IQuotaService>();
        quotas.CheckAndRecordAsync(Tenant, Bytes, 4, Stop).Returns(new QuotaCheckResult(false, Bytes, 9, 10, null));
        var provider = Substitute.For<IStorageService>();
        var service = Wrap(provider, quotas);
        var error = await Assert.ThrowsAsync<CustomException>(() =>
            service.UploadAsync<QuotaBoundaryTests>(StorageArea.Image(), FileType.Image, Stop));
        Assert.Equal(HttpStatusCode.InsufficientStorage, error.StatusCode);
        Assert.Equal("Storage.QuotaExceeded", error.MessageKey);
        Assert.Equal(new object[] { 9L, 10L }, error.MessageArgs);
        Assert.Empty(provider.ReceivedCalls());
        await quotas.DidNotReceive().RecordAsync(Tenant, Bytes, Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FailedWriteCompensatesEvenAfterRequestCancellation()
    {
        var quotas = Substitute.For<IQuotaService>();
        using var abort = new CancellationTokenSource();
        quotas.CheckAndRecordAsync(Tenant, Bytes, 4, abort.Token).Returns(Allowed);
        var provider = Substitute.For<IStorageService>();
        provider.UploadAsync<QuotaBoundaryTests>(Arg.Any<FileUploadRequest>(), FileType.Image, abort.Token)
            .Returns(async _ =>
            {
                await abort.CancelAsync();
                return await Task.FromCanceled<string>(abort.Token);
            });
        var service = Wrap(provider, quotas);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.UploadAsync<QuotaBoundaryTests>(StorageArea.Image(), FileType.Image, abort.Token));
        await quotas.Received(1).RecordAsync(Tenant, Bytes, -4, CancellationToken.None);
    }

    [Fact]
    public async Task InvalidContentAfterReservationRefundsTheWholeAmount()
    {
        using var area = new StorageArea();
        var quotas = Substitute.For<IQuotaService>();
        quotas.CheckAndRecordAsync(Tenant, Bytes, 4, Stop).Returns(Allowed);
        var service = Wrap(area.Local, quotas);
        var file = StorageArea.Image();
        file.Data[0] = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UploadAsync<QuotaBoundaryTests>(file, FileType.Image, Stop));
        await quotas.Received(1).RecordAsync(Tenant, Bytes, -4, CancellationToken.None);
        Assert.Empty(Directory.EnumerateFileSystemEntries(area.Root));
    }

    [Fact]
    public async Task FrozenRequestPreservesReservedSizeEvenWhenCallerMutatesItsList()
    {
        using var area = new StorageArea();
        var quotas = Substitute.For<IQuotaService>();
        var request = StorageArea.Image();
        quotas.CheckAndRecordAsync(Tenant, Bytes, 4, Stop).Returns(_ =>
        {
            request.Data.Add(8);
            return Allowed;
        });
        var service = Wrap(area.Local, quotas);
        var result = await service.UploadAsync<QuotaBoundaryTests>(request, FileType.Image, Stop);
        Assert.Equal(4, await area.Local.GetSizeAsync(result, Stop));
        Assert.Single(quotas.ReceivedCalls());
    }

    [Fact]
    public async Task ReadsAndSigningDoNotReserveBytesAndConcurrentDeletesRefundExactlyOnce()
    {
        using var area = new StorageArea();
        var quotas = Substitute.For<IQuotaService>();
        var service = Wrap(area.Local, quotas);
        var source = await area.Local.UploadAsync<QuotaBoundaryTests>(StorageArea.Image(), FileType.Image, Stop);
        Assert.True(await service.ExistsAsync(source, Stop));
        Assert.Equal(4, await service.GetSizeAsync(source, Stop));
        Assert.NotNull(await service.HeadObjectAsync(source, Stop));
        var file = await service.DownloadAsync(source, Stop);
        Assert.NotNull(file);
        await file.Stream.DisposeAsync();
        var ttl = TimeSpan.FromMinutes(1);
        await service.GenerateDownloadUrlAsync(source, ttl, cancellationToken: Stop);
        await service.GenerateUploadUrlAsync("uploads/profile/photo.jpg", "image/jpeg", 7, ttl, Stop);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GenerateUploadUrlAsync(Owned, "image/jpeg", 7, ttl, Stop));
        Assert.Empty(quotas.ReceivedCalls());

        await service.CopyAsync(source, Owned, Stop);
        await quotas.Received(1).RecordAsync(Tenant, Bytes, 4, CancellationToken.None);
        await Task.WhenAll(Enumerable.Range(0, 30).Select(_ =>
            Task.Run(() => Wrap(area.Local, quotas).RemoveAsync(Owned, Stop), Stop)));
        await quotas.Received(1).RecordAsync(Tenant, Bytes, -4, CancellationToken.None);
        Assert.True(await service.ExistsAsync(source, Stop));
        Assert.False(await service.ExistsAsync(Owned, Stop));
    }

    [Fact]
    public async Task FailedCopyOrStillVisibleDeleteNeverChangesTheBalance()
    {
        var quotas = Substitute.For<IQuotaService>();
        var provider = Substitute.For<IStorageService>();
        var service = Wrap(provider, quotas);
        provider.GetSizeAsync(Owned, Stop).Returns(15);
        provider.ExistsAsync(Owned, CancellationToken.None).Returns(true);
        await service.RemoveAsync(Owned, Stop);
        const string destination = "public/tenants/alpha/report.jpg";
        provider.CopyAsync(Owned, destination, Stop).ThrowsAsync(new IOException("rejected"));
        await Assert.ThrowsAsync<IOException>(() => service.CopyAsync(Owned, destination, Stop));
        Assert.Empty(quotas.ReceivedCalls());
    }

    [Fact]
    public async Task OnlyTheConfirmedRemoteRetryReleasesMeasuredBytes()
    {
        var quotas = Substitute.For<IQuotaService>();
        var client = Substitute.For<IAmazonS3>();
        var remote = new S3StorageService(client, Substitute.For<IAmazonS3>(),
            Options.Create(new S3StorageOptions { Bucket = "synthetic" }), NullLogger<S3StorageService>.Instance);
        var service = Wrap(remote, quotas);
        var metadata = new GetObjectMetadataResponse { HttpStatusCode = HttpStatusCode.OK, ContentLength = 16 };
        client.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => metadata, _ => metadata, _ =>
                throw new AmazonS3Exception("removed") { StatusCode = HttpStatusCode.NotFound });
        client.DeleteObjectAsync(Arg.Any<DeleteObjectRequest>(), Stop)
            .Returns(_ => throw new AmazonS3Exception("busy") { StatusCode = HttpStatusCode.ServiceUnavailable },
                _ => new DeleteObjectResponse { HttpStatusCode = HttpStatusCode.NoContent });

        await service.RemoveAsync(Owned, Stop);
        Assert.Empty(quotas.ReceivedCalls());
        await service.RemoveAsync(Owned, Stop);
        await quotas.Received(1).RecordAsync(Tenant, Bytes, -16, CancellationToken.None);
    }

    [Theory]
    [InlineData(Other)]
    [InlineData("tenants/beta/report.jpg")]
    [InlineData("public\\tenants\\beta\\report.jpg")]
    [InlineData("https://cdn.example.invalid/root/private/tenants/beta/report.jpg")]
    [InlineData("private/tenants/%62eta/report.jpg")]
    public async Task TenantBoundaryRejectsBothCopyOperandsAndAllForeignOperations(string foreign)
    {
        var quotas = Substitute.For<IQuotaService>();
        var provider = Substitute.For<IStorageService>();
        var service = Wrap(provider, quotas);
        var ttl = TimeSpan.FromSeconds(30);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CopyAsync(foreign, Owned, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.CopyAsync(Owned, foreign, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetSizeAsync(foreign, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.RemoveAsync(foreign, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.DownloadAsync(foreign, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.HeadObjectAsync(foreign, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ExistsAsync(foreign, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GenerateDownloadUrlAsync(foreign, ttl, cancellationToken: Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GenerateUploadUrlAsync(foreign, "image/jpeg", 12, ttl, Stop));
        Assert.Throws<UnauthorizedAccessException>(() => service.BuildPublicUrl(foreign));
        Assert.Empty(provider.ReceivedCalls());
        Assert.Empty(quotas.ReceivedCalls());
    }

    [Fact]
    public async Task AuthorizedInfrastructureWithoutTenantIsUnmetered()
    {
        using var area = new StorageArea();
        var quotas = Substitute.For<IQuotaService>();
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(null));
        var service = new QuotaMeteredStorageService(area.Local, quotas, accessor,
            NullLogger<QuotaMeteredStorageService>.Instance);
        var source = await service.UploadAsync<QuotaBoundaryTests>(StorageArea.Image(), FileType.Image, Stop);
        await service.CopyAsync(source, Owned, Stop);
        await service.RemoveAsync(source, Stop);
        Assert.True(await service.ExistsAsync(Owned, Stop));
        Assert.Empty(quotas.ReceivedCalls());
    }

    [Theory]
    [InlineData("local")]
    [InlineData("s3")]
    public void QuotaWrappingChangesOnlyTheStorageBoundaryLifetime(string provider)
    {
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:Provider"] = provider,
            ["QuotaOptions:Enabled"] = "true"
        }).Build();
        var services = new ServiceCollection();
        services.AddGhaylStorage(settings);
        Assert.Contains(services, d => d.ServiceType == typeof(IStorageService) && d.Lifetime == ServiceLifetime.Scoped);
        if (provider == "s3")
        {
            Assert.Contains(services, d => d.ServiceType == typeof(S3StorageService) &&
                d.Lifetime == ServiceLifetime.Transient);
        }
    }

    private static QuotaMeteredStorageService Wrap(IStorageService inner, IQuotaService quotas)
    {
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(new AppTenantInfo(Tenant, Tenant)));
        return new QuotaMeteredStorageService(inner, quotas, accessor,
            NullLogger<QuotaMeteredStorageService>.Instance);
    }
}
