using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Local;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using NSubstitute;
using Xunit;

namespace GhaylStack.Framework.Tests.Storage;

public sealed class PrivateLocalDownloadTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("private/tenants/alpha/a.jpg")]
    [InlineData("tenants/alpha/a.jpg")]
    public async Task ManagedAssetCannotUseAStorageOnlyGrant(string key)
    {
        using var area = new StorageArea();
        using var services = Services(area.Environment, out _);
        using var scope = services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<LocalStorageService>();
        var image = await service.UploadAsync<PrivateLocalDownloadTests>(StorageArea.Image(), FileType.Image, Stop);
        await service.CopyAsync(image, key, Stop);
        Assert.Throws<InvalidOperationException>(() => service.BuildPublicUrl(key));
        var app = new ApplicationBuilder(services).UseLocalDownloadProtection().UseStaticFiles().Build();
        var direct = await CallAsync(app, scope.ServiceProvider, "/" + key);
        Assert.Equal(StatusCodes.Status404NotFound, direct.Status);
        var ttl = TimeSpan.FromMinutes(2);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GenerateDownloadUrlAsync(key, ttl, "attachment; filename=original.jpg", Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GenerateUploadUrlAsync(key, "image/jpeg", 4, ttl, Stop));
    }

    [Theory]
    [InlineData("private/exports/tenants/alpha/a.jpg")]
    [InlineData("private/reports/tenants/alpha/a.jpg")]
    public async Task AuthorizedRangesRequireTheTemporaryCapability(string key)
    {
        using var area = new StorageArea();
        using var files = new PhysicalFileProvider(area.Root);
        area.Environment.WebRootFileProvider.Returns(files);
        using var services = Services(area.Environment, out var tenant);
        using var scope = services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<LocalStorageService>();
        var image = await service.UploadAsync<PrivateLocalDownloadTests>(StorageArea.Image(), FileType.Image, Stop);
        await service.CopyAsync(image, key, Stop);
        Assert.Throws<InvalidOperationException>(() => service.BuildPublicUrl(key));
        var app = new ApplicationBuilder(services).UseLocalDownloadProtection().UseStaticFiles().Build();
        var visible = await CallAsync(app, scope.ServiceProvider, "/" + image);
        Assert.Equal(StatusCodes.Status200OK, visible.Status);
        Assert.Equal(StorageArea.Image().Data, visible.Bytes);

        var direct = await CallAsync(app, scope.ServiceProvider, "/" + key);
        Assert.Equal(StatusCodes.Status404NotFound, direct.Status);
        var ttl = TimeSpan.FromMinutes(2);
        var url = await service.GenerateDownloadUrlAsync(key, ttl, "attachment; filename=original.jpg", Stop);
        Assert.False(url.IsAbsoluteUri);
        var range = await CallAsync(app, scope.ServiceProvider, url.OriginalString, range: "bytes=1-2");
        Assert.Equal(StatusCodes.Status206PartialContent, range.Status);
        Assert.Equal(new byte[] { 0xd8, 0xff }, range.Bytes);
        Assert.Equal("attachment; filename=original.jpg", range.Headers.ContentDisposition.ToString());
        Assert.Contains("no-store", range.Headers.CacheControl.ToString(), StringComparison.Ordinal);
        Assert.Equal("no-referrer", range.Headers["Referrer-Policy"].ToString());
        Assert.Equal("nosniff", range.Headers.XContentTypeOptions.ToString());
        var head = await CallAsync(app, scope.ServiceProvider, url.OriginalString, method: "HEAD");
        Assert.Equal(StatusCodes.Status200OK, head.Status);
        Assert.Equal(4, head.Headers.ContentLength);
        Assert.Empty(head.Bytes);
        var inline = await service.GenerateDownloadUrlAsync(key, ttl, "inline", Stop);
        var result = await CallAsync(app, scope.ServiceProvider, inline.OriginalString);
        Assert.Equal("inline", result.Headers.ContentDisposition.ToString());
        Assert.Equal(StorageArea.Image().Data, result.Bytes);

        var expired = await service.GenerateDownloadUrlAsync(key, TimeSpan.FromSeconds(-5), cancellationToken: Stop);
        var gone = await CallAsync(app, scope.ServiceProvider, expired.OriginalString);
        Assert.Equal(StatusCodes.Status404NotFound, gone.Status);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GenerateDownloadUrlAsync(key, ttl, "inline\r\nX-Unwanted: 1", Stop));
        tenant.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(new AppTenantInfo("beta", "beta")));
        var foreign = await CallAsync(app, scope.ServiceProvider, url.OriginalString);
        Assert.Equal(StatusCodes.Status404NotFound, foreign.Status);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.GenerateDownloadUrlAsync(key, ttl, cancellationToken: Stop));
    }

    [Theory]
    [InlineData("/PrIvAtE/a.jpg")]
    [InlineData("/privatE./a.jpg")]
    [InlineData("/%70rivate/a.jpg")]
    [InlineData("//private/a.jpg")]
    [InlineData("/tenantS/alpha/a.jpg")]
    [InlineData("/public/../private/a.jpg")]
    [InlineData("/public%5c..%5cprivate/a.jpg")]
    [InlineData("/private\\secret.jpg")]
    [InlineData("/_ghayl/download?grant=invalid")]
    public async Task AlternateSpellingsCannotFallThroughToStaticFiles(string path)
    {
        using var area = new StorageArea();
        using var services = Services(area.Environment, out _);
        var builder = new ApplicationBuilder(services).UseLocalDownloadProtection();
        builder.Run(context =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });
        var result = await CallAsync(builder.Build(), services, path);
        Assert.Equal(StatusCodes.Status404NotFound, result.Status);
    }

    private static ServiceProvider Services(IWebHostEnvironment environment,
        out IMultiTenantContextAccessor<AppTenantInfo> tenant)
    {
        tenant = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        tenant.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(new AppTenantInfo("alpha", "alpha")));
        var services = new ServiceCollection();
        services.AddLogging().AddOptions().AddSingleton(environment).AddSingleton(tenant);
        services.AddGhaylLocalFileStorage();
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static async Task<(int Status, byte[] Bytes, IHeaderDictionary Headers)> CallAsync(
        RequestDelegate app, IServiceProvider services, string target, string method = "GET", string? range = null)
    {
        var context = new DefaultHttpContext { RequestServices = services, RequestAborted = Stop };
        var parts = target.Split('?', 2);
        context.Request.Method = method;
        context.Request.Path = parts[0];
        if (parts.Length == 2)
        {
            context.Request.QueryString = new QueryString("?" + parts[1]);
        }

        if (range is not null)
        {
            context.Request.Headers.Range = range;
        }

        using var body = new MemoryStream();
        context.Response.Body = body;
        await app(context);
        return (context.Response.StatusCode, body.ToArray(), context.Response.Headers);
    }
}
