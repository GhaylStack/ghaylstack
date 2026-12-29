using System.Net;
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Local;
using GhaylStack.Framework.Storage.S3;
using GhaylStack.Framework.Storage.Services;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace GhaylStack.Framework.Tests.Storage;

public sealed class S3StorageAcceptanceTests
{
    private const string Bucket = "synthetic-objects";
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Prefix", "public")]
    [InlineData("Prefix", "  ///PuBlIc/images")]
    [InlineData("Prefix", "//private/")]
    [InlineData("Prefix", "%70ublic")]
    [InlineData("Prefix", "../root")]
    [InlineData("PresignServiceUrl", "bad")]
    [InlineData("PresignServiceUrl", "ftp://invalid.example.invalid")]
    [InlineData("PresignServiceUrl", "https://user@cdn.example.invalid")]
    [InlineData("PresignServiceUrl", "https://cdn.example.invalid?query")]
    [InlineData("PresignServiceUrl", "https://cdn.example.invalid/#anchor")]
    [InlineData("PresignServiceUrl", "https://cdn.example.invalid/path")]
    [InlineData("PresignServiceUrl", "https://cdn.example.invalid/%2e%2e")]
    [InlineData("PresignServiceUrl", "https://cdn.example.invalid//")]
    public async Task InvalidConfigurationIsRejectedOnlyForTheSelectedProvider(string property, string invalid)
    {
        var name = "Storage:S3:" + property;
        var configuration = Config();
        configuration[name] = invalid;
        var services = new ServiceCollection();
        Assert.Same(services, services.AddGhaylStorage(configuration));
        using var provider = services.BuildServiceProvider();
        var error = await Assert.ThrowsAsync<OptionsValidationException>(async () =>
            await provider.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(Stop));
        Assert.Contains(name, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(invalid, error.Message, StringComparison.Ordinal);
        configuration["Storage:Provider"] = "other";
        var local = new ServiceCollection();
        Assert.Same(local, local.AddGhaylStorage(configuration));
        Assert.Contains(local, d => d.ServiceType == typeof(LocalStorageService) &&
            d.Lifetime == ServiceLifetime.Scoped);
        Assert.DoesNotContain(local, d => d.ServiceType == typeof(IAmazonS3));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("files/public")]
    [InlineData("publicity")]
    [InlineData("/workspace/pictures/")]
    public async Task NamespaceValidationPreservesAllowedPrefixes(string? prefix)
    {
        var configuration = Config();
        configuration["Storage:S3:Prefix"] = prefix;
        configuration["Storage:S3:PresignServiceUrl"] = "   https://cdn.example.invalid:9443/   ";
        var services = new ServiceCollection();
        services.AddGhaylStorage(configuration);
        using var provider = services.BuildServiceProvider();
        await provider.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(Stop);
    }

    [Fact]
    public void MissingBucketFailsBeforeSdkClientCreation()
    {
        var settings = Config();
        settings["Storage:S3:Bucket"] = null;
        using var provider = new ServiceCollection().AddLogging().AddGhaylStorage(settings).BuildServiceProvider();
        var missing = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IStorageService>());
        Assert.Contains("Storage:S3:Bucket", missing.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, null, null, false, "files/public/a.jpg")]
    [InlineData("us-east-1", null, null, true, "https://synthetic-objects.s3.amazonaws.com/files/public/a.jpg")]
    [InlineData("eu-west-1", null, null, true, "https://synthetic-objects.s3.eu-west-1.amazonaws.com/files/public/a.jpg")]
    [InlineData(null, "http://internal.invalid", null, false, "http://internal.invalid/synthetic-objects/files/public/a.jpg")]
    [InlineData(null, "http://internal.invalid", "https://cdn.invalid/site/", false, "https://cdn.invalid/site/files/public/a.jpg")]
    [InlineData(null, null, "https://cdn.invalid/files", true, "https://cdn.invalid/files/public/a.jpg")]
    public void NamespaceAppearsOnceAndPublicReferenceRoundTrips(string? region, string? origin,
        string? publicBase, bool publicRead, string reference)
    {
        var options = Settings();
        options.PublicRead = publicRead;
        options.Region = region;
        options.ServiceUrl = origin;
        options.PublicBaseUrl = publicBase;
        var service = Service(Substitute.For<IAmazonS3>(), options);
        Assert.Equal(reference, service.BuildPublicUrl("/public/a.jpg"));
        Assert.Equal(reference, service.BuildPublicUrl("files/public/a.jpg"));
        Assert.Equal(reference, service.BuildPublicUrl(reference));
    }

    [Theory]
    [InlineData("http://sign.example.invalid:9050", "http", "https://store.example.invalid:9040")]
    [InlineData("  https://sign.example.invalid:9050/  ", "https", "http://store.example.invalid:9040")]
    [InlineData(null, "http", "http://sign.example.invalid:9050")]
    public async Task LocalOnlySdkSigningKeepsDistinctClientsAndConfiguredProtocol(
        string? signer, string protocol, string transport)
    {
        var configuration = Config();
        configuration["Storage:S3:ServiceUrl"] = transport;
        configuration["Storage:S3:PresignServiceUrl"] = signer;
        configuration["Storage:S3:ForcePathStyle"] = "true";
        // Fresh random test-only inputs keep the SDK on its local signing path.
        configuration["Storage:S3:AccessKey"] = RandomNumberGenerator.GetHexString(20);
        configuration["Storage:S3:SecretKey"] = RandomNumberGenerator.GetHexString(40);
        var services = new ServiceCollection();
        services.AddLogging().AddGhaylStorage(configuration);
        using var provider = services.BuildServiceProvider();
        var store = provider.GetRequiredService<IAmazonS3>();
        const string signerKey = "Ghayl.Storage.S3.Presign";
        var signing = provider.GetRequiredKeyedService<IAmazonS3>(signerKey);
        Assert.NotSame(store, signing);
        Assert.Same(store, provider.GetRequiredService<IAmazonS3>());
        Assert.Same(signing, provider.GetRequiredKeyedService<IAmazonS3>(signerKey));
        var service = provider.GetRequiredService<IStorageService>();
        Assert.NotSame(service, provider.GetRequiredService<IStorageService>());
        const string managed = "private/tenants/alpha/original.pdf";
        var ttl = TimeSpan.FromMinutes(4);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.GenerateUploadUrlAsync(managed, "application/pdf", 80, ttl, Stop));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.GenerateDownloadUrlAsync(managed, ttl, cancellationToken: Stop));
        Assert.Throws<InvalidOperationException>(() => service.BuildPublicUrl(managed));
        const string key = "private/exports/original.pdf";
        var upload = await service.GenerateUploadUrlAsync(key, "application/pdf", 80, ttl, Stop);
        Assert.Equal("application/pdf", upload.RequiredHeaders["Content-Type"]);
        Assert.Equal(protocol, upload.Url.Scheme);
        Assert.Equal("sign.example.invalid", upload.Url.Host);
        Assert.Equal(9050, upload.Url.Port);
        Assert.Equal("/synthetic-objects/files/" + key, upload.Url.AbsolutePath);
        var uploadQuery = QueryHelpers.ParseQuery(upload.Url.Query);
        Assert.True(uploadQuery.ContainsKey("X-Amz-Signature"));
        Assert.Contains("content-type", uploadQuery["X-Amz-SignedHeaders"].ToString(), StringComparison.Ordinal);
        const string disposition = "attachment; filename=original.pdf";
        var download = await service.GenerateDownloadUrlAsync(key, ttl, disposition, Stop);
        Assert.Equal(protocol, download.Scheme);
        Assert.Equal(upload.Url.AbsolutePath, download.AbsolutePath);
        Assert.Equal("sign.example.invalid", download.Host);
        var query = QueryHelpers.ParseQuery(download.Query);
        Assert.Equal(disposition, query["response-content-disposition"].ToString());
        Assert.True(query.ContainsKey("X-Amz-Signature"));
        Assert.Equal(transport + "/synthetic-objects/files/" + key, service.BuildPublicUrl(key));
    }

    [Fact]
    public void SharedHostUsesTheMostSpecificConfiguredBase()
    {
        var options = Settings();
        options.ServiceUrl = "https://shared.invalid";
        options.PublicBaseUrl = "https://shared.invalid";
        var service = Service(Substitute.For<IAmazonS3>(), options);
        Assert.Equal("https://shared.invalid/files/public/f.jpg",
            service.BuildPublicUrl("https://shared.invalid/synthetic-objects/files/public/f.jpg"));
    }

    [Fact]
    public async Task UploadUsesValidatedMetadataAndDownloadReleasesTheSdkBody()
    {
        var client = Substitute.For<IAmazonS3>();
        var options = Settings();
        options.PublicBaseUrl = "https://cdn.example.invalid/base";
        var service = Service(client, options);
        var data = StorageArea.Image();
        string? key = null;
        client.PutObjectAsync(Arg.Any<PutObjectRequest>(), Stop).Returns(call =>
        {
            var put = call.Arg<PutObjectRequest>();
            key = put.Key;
            Assert.Equal(Bucket, put.BucketName);
            Assert.Equal("image/jpeg", put.ContentType);
            Assert.Equal(data.Data, Assert.IsType<MemoryStream>(put.InputStream).ToArray());
            return new PutObjectResponse { HttpStatusCode = HttpStatusCode.OK };
        });
        var reference = await service.UploadAsync<S3StorageAcceptanceTests>(data, FileType.Image, Stop);
        Assert.NotNull(key);
        Assert.StartsWith("files/public/uploads/", key, StringComparison.Ordinal);
        Assert.Equal(options.PublicBaseUrl + "/" + key, reference);
        using var body = new MemoryStream(data.Data.ToArray());
        using var get = new GetObjectResponse
        {
            HttpStatusCode = HttpStatusCode.OK, ResponseStream = body, ContentLength = body.Length
        };
        get.Headers.ContentType = "image/jpeg";
        client.GetObjectAsync(Arg.Is<GetObjectRequest>(r => r.Key == key && r.BucketName == Bucket), Stop)
            .Returns(get);
        var downloaded = await service.DownloadAsync(reference, Stop);
        Assert.NotNull(downloaded);
        Assert.Equal(4, downloaded.ContentLength);
        Assert.Equal("image/jpeg", downloaded.ContentType);
        Assert.Equal(Path.GetFileName(key), downloaded.FileName);
        await using (var stream = downloaded.Stream)
        {
            var observed = new byte[data.Data.Count];
            await stream.ReadExactlyAsync(observed, Stop);
            Assert.Equal(data.Data, observed);
            Assert.True(body.CanRead);
        }

        Assert.False(body.CanRead);
        await downloaded.Stream.DisposeAsync();
    }

    [Fact]
    public async Task HeadSeparatesMissingObjectsFromTransientErrors()
    {
        var client = Substitute.For<IAmazonS3>();
        var service = Service(client, Settings());
        const string key = "private/asset.pdf";
        var modified = DateTime.UtcNow;
        var metadata = new GetObjectMetadataResponse
        {
            HttpStatusCode = HttpStatusCode.OK, ContentLength = 87, LastModified = modified, ETag = "sample"
        };
        client.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), Stop).Returns(metadata);
        var head = await service.HeadObjectAsync(key, Stop);
        Assert.NotNull(head);
        Assert.Equal(87, head.SizeBytes);
        Assert.Equal("sample", head.ETag);
        Assert.Equal(new DateTimeOffset(modified), head.LastModified);
        Assert.Equal("application/octet-stream", head.ContentType);
        client.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), Stop)
            .ThrowsAsync(new AmazonS3Exception("missing") { StatusCode = HttpStatusCode.NotFound });
        Assert.Null(await service.HeadObjectAsync(key, Stop));
        Assert.False(await service.ExistsAsync(key, Stop));
        Assert.Equal(0, await service.GetSizeAsync(key, Stop));
        client.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), Stop)
            .ThrowsAsync(new AmazonS3Exception("busy") { StatusCode = HttpStatusCode.ServiceUnavailable });
        await Assert.ThrowsAsync<AmazonS3Exception>(() => service.ExistsAsync(key, Stop));
    }

    [Fact]
    public async Task LegacyServerSideCopyPreservesSourceAndRejectsUnsuccessfulResponses()
    {
        var client = Substitute.For<IAmazonS3>();
        var service = Service(client, Settings());
        client.CopyObjectAsync(Arg.Any<CopyObjectRequest>(), Stop)
            .Returns(new CopyObjectResponse { HttpStatusCode = HttpStatusCode.OK },
                new CopyObjectResponse { HttpStatusCode = HttpStatusCode.Forbidden });
        const string source = "tenants/alpha/asset.bin";
        const string destination = "private/tenants/alpha/asset.bin";
        await service.CopyAsync(source, destination, Stop);
        await client.Received(1).CopyObjectAsync(Arg.Is<CopyObjectRequest>(r =>
            r.SourceBucket == Bucket && r.DestinationBucket == Bucket &&
            r.SourceKey == "files/" + source && r.DestinationKey == "files/" + destination), Stop);
        await Assert.ThrowsAsync<IOException>(() => service.CopyAsync(destination, source, Stop));
        await client.DidNotReceive().DeleteObjectAsync(Arg.Any<DeleteObjectRequest>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("../private/f")]
    [InlineData("public/%2E%2E/private/f")]
    [InlineData("public/%252E%252E/private/f")]
    [InlineData("https://cdn.example.invalid/base/public/../private/f")]
    [InlineData("https://cdn.example.invalid/base2/public/f")]
    [InlineData("https://foreign.example.invalid/base/public/f")]
    [InlineData("https://user@cdn.example.invalid/base/public/f")]
    [InlineData("uploads\\file")]
    [InlineData("file:///uploads/file")]
    [InlineData("")]
    public async Task UntrustedReferencesCannotPerformOperations(string path)
    {
        var client = Substitute.For<IAmazonS3>();
        var options = Settings();
        options.PublicBaseUrl = "https://cdn.example.invalid/base";
        var service = Service(client, options);
        await service.RemoveAsync(path, Stop);
        Assert.False(await service.ExistsAsync(path, Stop));
        Assert.Null(await service.DownloadAsync(path, Stop));
        await Assert.ThrowsAsync<ArgumentException>(() => service.CopyAsync(path, "private/f", Stop));
        await Assert.ThrowsAsync<ArgumentException>(() => service.CopyAsync("public/f", path, Stop));
        Assert.Empty(client.ReceivedCalls());
    }

    private static S3StorageService Service(IAmazonS3 client, S3StorageOptions settings) =>
        new(client, Substitute.For<IAmazonS3>(), Options.Create(settings), NullLogger<S3StorageService>.Instance);

    private static S3StorageOptions Settings() => new() { Bucket = Bucket, Prefix = "/files/" };

    private static IConfigurationRoot Config() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:Provider"] = "S3",
            ["Storage:S3:Bucket"] = Bucket,
            ["Storage:S3:Prefix"] = "files"
        }).Build();
}
