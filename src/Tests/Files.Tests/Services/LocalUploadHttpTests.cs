using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Extensions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Local;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Services.Uploads;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Files.Tests.Services;

/// <summary>Exercise the registered upload middleware using in-process requests and a private local volume.</summary>
public sealed class LocalUploadHttpTests : IDisposable
{
    private const string Origin = "https://uploads.example.test";
    private const string Route = "/_ghayl/upload";
    private const string Type = "application/pdf";
    private const int Maximum = 131077;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);
    private static readonly string Key = UploadPath.Pending("alpha", "MyFiles", Guid.NewGuid(), "manual.pdf",
        DateTimeOffset.UnixEpoch, Visibility.Private, Maximum, "documents");
    private readonly DirectoryInfo _area = Directory.CreateTempSubdirectory("local-http-");
    private readonly IWebHostEnvironment _environment = Substitute.For<IWebHostEnvironment>();
    private readonly IMultiTenantStore<AppTenantInfo> _authority = Substitute.For<IMultiTenantStore<AppTenantInfo>>();
    private static CancellationToken Stop => TestContext.Current.CancellationToken;
    private string Target => Path.Combine(_area.FullName, Key);

    private ServiceProvider Services(int authorities = 1, string environment = "Development", string origin = Origin)
    {
        _environment.EnvironmentName.Returns(environment);
        _environment.WebRootPath.Returns(_area.FullName);
        _authority.GetAsync("alpha").Returns(Tenant("alpha"));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Files:PublicDelivery:EnableLocalUploadHttp"] = "true",
            ["Files:PublicDelivery:Origin"] = origin
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging().AddSingleton(_environment);
        services.AddMultiTenant<AppTenantInfo>();
        for (var i = 0; i < authorities; i++)
        {
            services.AddSingleton(i == 0 ? _authority : Substitute.For<IMultiTenantStore<AppTenantInfo>>());
        }

        services.AddGhaylStorage(config);
        return services.BuildServiceProvider(validateScopes: true);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 65539)]
    [InlineData(true, Maximum)]
    [InlineData(false, Maximum)]
    public async Task SingleUseGrantPublishesExactBytesAndRejectsAnIndependentOverwrite(bool knownLength, int size)
    {
        using var services = Services();
        var grant = await IssueAsync(services);
        var data = Enumerable.Range(0, size).Select(i => (byte)(i % 251)).ToArray();
        var previous = Select(services, null);
        Assert.Equal(204, await PutAsync(services, grant, data, request =>
            request.ContentLength = knownLength ? size : null));
        Assert.Same(previous, services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>().MultiTenantContext);
        Assert.Equal(404, await PutAsync(services, grant, [1]));
        Assert.Equal(409, await PutAsync(services, await IssueAsync(services), [2]));
        Assert.Equal(data, await File.ReadAllBytesAsync(Target, Stop));
        AssertNoResidue();
        using var scope = services.CreateScope();
        Select(services, Tenant("alpha"));
        var storage = scope.ServiceProvider.GetRequiredService<LocalStorageService>();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            storage.GenerateDownloadUrlAsync(Key, Lifetime, cancellationToken: Stop));
        await scope.ServiceProvider.GetRequiredService<IUploadSnapshotStore>().RemoveStagingAsync(Key, Stop);
        Assert.False(File.Exists(Target));
    }

    [Theory]
    [InlineData(0, 0, 400)]
    [InlineData(0, null, 400)]
    [InlineData(4, 5, 400)]
    [InlineData(5, 4, 400)]
    [InlineData(Maximum + 1, null, 400)]
    [InlineData(4, Maximum + 1, 413)]
    public async Task InvalidLengthsConsumeTheGrantAndLeaveNoFile(int actual, int? declared, int expected)
    {
        using var services = Services();
        var grant = await IssueAsync(services);
        Assert.Equal(expected, await PutAsync(services, grant, new byte[actual], request =>
            request.ContentLength = declared));
        Assert.Equal(404, await PutAsync(services, grant, [1]));
        Assert.False(File.Exists(Target));
        AssertNoResidue();
    }

    [Theory]
    [InlineData("Content-Type", "image/png")]
    [InlineData("Content-Encoding", "gzip")]
    [InlineData("Content-Range", "bytes 0-2/15")]
    public async Task BodyMetadataCannotChangeTheGrantContract(string header, string value)
    {
        using var services = Services();
        var grant = await IssueAsync(services);
        Assert.Equal(400, await PutAsync(services, grant, [1, 2, 3], request => request.Headers[header] = value));
        Assert.Equal(404, await PutAsync(services, grant, [1]));
        Assert.False(File.Exists(Target));
    }

    [Theory]
    [InlineData("Authorization")]
    [InlineData("Proxy-Authorization")]
    [InlineData("Cookie")]
    [InlineData(MultitenancyConstants.Identifier)]
    public async Task CredentialBearingRequestsCannotUseOrConsumeTheAnonymousGrant(string header)
    {
        using var services = Services();
        var grant = await IssueAsync(services);
        Assert.Equal(404, await PutAsync(services, grant, [1], request => request.Headers[header] = "present"));
        Assert.False(File.Exists(Target));
        Assert.Equal(204, await PutAsync(services, grant, [2]));
        Assert.Equal(new byte[] { 2 }, await File.ReadAllBytesAsync(Target, Stop));
    }

    [Fact]
    public async Task OnlyAnAnonymousPutAtTheExactRouteAndRawTargetConsumesTheGrant()
    {
        using var services = Services();
        var grant = await IssueAsync(services);
        Assert.Equal(404, await PutAsync(services, grant, [1], request => request.Method = HttpMethods.Post));
        Assert.Equal(404, await PutAsync(services, grant, [1], request => request.PathBase = "/app"));
        Assert.Equal(404, await PutAsync(services, grant, [1], request => request.Path = "/_GHAYL/UPLOAD"));
        Assert.Equal(404, await PutAsync(services, grant, [1], request => request.Path = Route + "/more"));
        Assert.Equal(404, await PutAsync(services, grant, [1], request =>
            request.HttpContext.Features.Get<IHttpRequestFeature>()!.RawTarget = Route));
        Assert.Equal(404, await PutAsync(services, grant, [1], request =>
            request.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity("Test"))));
        Assert.Equal(404, await PutAsync(services, new Uri(grant.AbsoluteUri + "&more=1"), [1]));
        Assert.False(File.Exists(Target));
        Assert.Equal(204, await PutAsync(services, grant, [2]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task ExactlyOneAuthoritativeTenantStoreIsRequired(int authorities)
    {
        using var services = Services(authorities);
        var grant = await IssueAsync(services);
        Assert.Equal(404, await PutAsync(services, grant, [1]));
        Assert.False(File.Exists(Target));
    }

    [Fact]
    public async Task AForeignAmbientTenantCannotSpendAnUploadOnTheIssuingTenantsBehalf()
    {
        using var services = Services();
        var grant = await IssueAsync(services);
        var previous = Select(services, Tenant("beta"));
        Assert.Equal(404, await PutAsync(services, grant, [1]));
        Assert.Same(previous, services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>().MultiTenantContext);
        Assert.False(File.Exists(Target));
    }

    [Fact]
    public async Task TenantRevocationAtThePublicationCheckRollsBackTheCompletedBody()
    {
        using var services = Services();
        var grant = await IssueAsync(services);
        var inactive = Tenant("alpha");
        inactive.Deactivate();
        _authority.GetAsync("alpha").Returns(Tenant("alpha"), inactive);
        Assert.Equal(404, await PutAsync(services, grant, new byte[Maximum]));
        await _authority.Received(2).GetAsync("alpha");
        Assert.False(File.Exists(Target));
        AssertNoResidue();
        Assert.Equal(404, await PutAsync(services, grant, [2]));
    }

    [Fact]
    public async Task OnlyOneRequestCanClaimAGrantWhileTheTenantLookupIsPending()
    {
        using var services = Services();
        var grant = await IssueAsync(services);
        var lookup = new TaskCompletionSource<AppTenantInfo?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _authority.GetAsync("alpha").Returns(lookup.Task, Task.FromResult<AppTenantInfo?>(Tenant("alpha")));
        var first = PutAsync(services, grant, [7, 5, 3]);
        try
        {
            Assert.False(first.IsCompleted);
            Assert.Equal(404, await PutAsync(services, grant, [9]));
            Assert.False(File.Exists(Target));
        }
        finally
        {
            lookup.SetResult(Tenant("alpha"));
        }

        Assert.Equal(204, await first);
        Assert.Equal(new byte[] { 7, 5, 3 }, await File.ReadAllBytesAsync(Target, Stop));
    }

    [Fact]
    public async Task ACancelledRequestCannotPublishOrRetry()
    {
        using var services = Services();
        var grant = await IssueAsync(services);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        Assert.Equal(404, await PutAsync(services, grant, [1], request =>
            request.HttpContext.RequestAborted = cancelled.Token));
        Assert.Equal(404, await PutAsync(services, grant, [2]));
        Assert.False(File.Exists(Target));
        AssertNoResidue();
    }

    [Theory]
    [InlineData("beta", 1)]
    [InlineData("alpha", -30)]
    public async Task AForeignOrExpiredTenantRecordCannotAuthorizeTheUpload(string id, int days)
    {
        using var services = Services();
        var grant = await IssueAsync(services);
        var tenant = Tenant(id);
        tenant.ValidUpto = DateTime.UtcNow.AddDays(days);
        _authority.GetAsync("alpha").Returns(tenant);
        Assert.Equal(404, await PutAsync(services, grant, [1]));
        Assert.Empty(_area.EnumerateFiles("*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task AGrantMustMatchThePendingLimitAndMediaTypeAndHaveAPositiveLifetime()
    {
        using var services = Services();
        using var scope = services.CreateScope();
        Select(services, Tenant("alpha"));
        var storage = scope.ServiceProvider.GetRequiredService<LocalStorageService>();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            storage.GenerateUploadUrlAsync(Key, Type, Maximum + 1, Lifetime, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            storage.GenerateUploadUrlAsync(Key, "image/png", Maximum, Lifetime, Stop));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            storage.GenerateUploadUrlAsync(Key, Type, Maximum, TimeSpan.Zero, Stop));
        Assert.Empty(_area.EnumerateFileSystemInfos());
    }

    [Fact]
    public async Task AProviderFailureAtRecheckReturnsNoDetailsAndRollsBack()
    {
        using var services = Services();
        var grant = await IssueAsync(services);
        _authority.GetAsync("alpha").Returns(_ => Task.FromResult<AppTenantInfo?>(Tenant("alpha")),
            _ => Task.FromException<AppTenantInfo?>(new IOException("provider detail")));
        Assert.Equal(503, await PutAsync(services, grant, [9, 7, 5]));
        Assert.False(File.Exists(Target));
        AssertNoResidue();
    }

    [Fact]
    public async Task AGrantCannotBeRedeemedAfterTheStorageRootChanges()
    {
        using var services = Services();
        var grant = await IssueAsync(services);
        var other = _area.CreateSubdirectory("other");
        _environment.WebRootPath.Returns(other.FullName);
        Assert.Equal(404, await PutAsync(services, grant, [1]));
        Assert.Empty(_area.EnumerateFiles("*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("Production", Origin)]
    [InlineData("Development", "http://uploads.example.test")]
    [InlineData("Development", "https://uploads.example.test/path")]
    [InlineData("Development", "https://uploads.example.test?q=1")]
    public void AnUntrustedHttpOriginPreventsLocalProviderActivation(string environment, string origin)
    {
        using var services = Services(environment: environment, origin: origin);
        using var scope = services.CreateScope();
        Assert.Throws<OptionsValidationException>(() => scope.ServiceProvider.GetRequiredService<LocalStorageService>());
    }

    private static AppTenantInfo Tenant(string id) =>
        new(id, id) { IsActive = true, ValidUpto = DateTime.UtcNow.AddDays(1) };

    private static MultiTenantContext<AppTenantInfo> Select(IServiceProvider services, AppTenantInfo? tenant)
    {
        var context = new MultiTenantContext<AppTenantInfo>(tenant);
        services.GetRequiredService<IMultiTenantContextSetter>().MultiTenantContext = context;
        return context;
    }

    private static async Task<Uri> IssueAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        Select(scope.ServiceProvider, Tenant("alpha"));
        var provider = scope.ServiceProvider.GetRequiredService<LocalStorageService>();
        var grant = await provider.GenerateUploadUrlAsync(Key, Type, Maximum, Lifetime, Stop);
        Assert.Equal(Origin, grant.Url.GetLeftPart(UriPartial.Authority));
        Assert.Equal(Route, grant.Url.AbsolutePath);
        Assert.Equal(Type, grant.RequiredHeaders["Content-Type"]);
        return grant.Url;
    }

    private static async Task<int> PutAsync(IServiceProvider services, Uri grant, byte[] body,
        Action<HttpRequest>? configure = null)
    {
        var app = new ApplicationBuilder(services).UseLocalUploadProtection();
        app.Run(_ => throw new InvalidOperationException("Upload request reached static serving."));
        using var input = new MemoryStream(body, writable: false);
        using var output = new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = services, RequestAborted = Stop };
        var pages = Substitute.For<IStatusCodePagesFeature>();
        pages.Enabled = true;
        context.Features.Set(pages);
        var raw = context.Features.Get<IHttpRequestFeature>()!;
        raw.RawTarget = grant.PathAndQuery;
        context.Request.Path = grant.AbsolutePath;
        context.Request.Method = HttpMethods.Put;
        context.Request.QueryString = new QueryString(grant.Query);
        context.Request.ContentType = Type;
        context.Request.ContentLength = body.Length;
        context.Request.Body = input;
        context.Response.Body = output;
        configure?.Invoke(context.Request);
        await app.Build()(context);
        Assert.True(input.CanRead);
        Assert.False(pages.Enabled);
        Assert.False(context.Request.QueryString.HasValue);
        Assert.Equal(Route, raw.RawTarget);
        Assert.Equal(0, output.Length);
        Assert.Equal(0, context.Response.ContentLength);
        Assert.Equal("private, no-store", context.Response.Headers.CacheControl.ToString());
        Assert.Equal("no-referrer", context.Response.Headers["Referrer-Policy"].ToString());
        Assert.Equal("nosniff", context.Response.Headers.XContentTypeOptions.ToString());
        return context.Response.StatusCode;
    }

    private void AssertNoResidue() => Assert.Empty(_area.EnumerateFiles("*.tmp", SearchOption.AllDirectories));
    public void Dispose() => _area.Delete(recursive: true);
}
