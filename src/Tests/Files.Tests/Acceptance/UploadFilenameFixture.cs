using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using Files.Tests.Services;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Extensions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Persistence.Inteceptors;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Local;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Framework.Web.Mediator.Behaviors;
using GhaylStack.Modules.Files;
using GhaylStack.Modules.Files.Authorization;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Features.v1.ChangeVisibility;
using GhaylStack.Modules.Files.Features.v1.DeleteFile;
using GhaylStack.Modules.Files.Features.v1.FinalizeUpload;
using GhaylStack.Modules.Files.Features.v1.GetFileDownloadUrl;
using GhaylStack.Modules.Files.Features.v1.GetFileMetadata;
using GhaylStack.Modules.Files.Features.v1.RequestUploadUrl;
using GhaylStack.Modules.Files.Jobs.Cleanup;
using GhaylStack.Modules.Files.Services;
using GhaylStack.Modules.Files.Services.Delivery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Files.Tests.Acceptance;

// A fresh SQLite connection, storage root and ephemeral signing provider per case.
// Each command, download admission and persisted observation gets a fresh context.
internal sealed class UploadFilenameFixture : IDisposable
{
    internal const string Tenant = "acme";
    internal const string OtherTenant = "globex";
    internal const string Media = "application/pdf";
    internal const long Maximum = 1024;
    internal static readonly Guid Owner = new("21000000-0000-4000-a000-000000000001");
    internal static readonly Guid Peer = new("21000000-0000-4000-a000-000000000002");
    internal static CancellationToken Stop => TestContext.Current.CancellationToken;
    internal static byte[] Body => "%PDF-1.7\n% specimen A\n%%EOF\n"u8.ToArray();
    internal static byte[] SecondBody => "%PDF-1.7\n% specimen B\n%%EOF\n"u8.ToArray();

    private readonly RelocationFixture _rows = new();
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("filename-");
    private readonly ServiceProvider _services;
    private readonly IServiceScope _scope;
    private readonly RequestDelegate _pipeline;
    private readonly ICurrentUser _caller = Substitute.For<ICurrentUser>();
    private readonly IFileGrantIdentity _identity = Substitute.For<IFileGrantIdentity>();
    private readonly FileAccessPolicyRegistry _policies = new([new DefaultUploaderOnlyPolicy("MyFiles")]);
    private readonly IOptions<FilesOptions> _options = Options.Create(new FilesOptions
    {
        Categories = { ["Document"] = new() { AllowedExtensions = [".pdf"], MaxBytes = Maximum } }
    });
    private readonly Journal _outbox = new();
    private readonly IMultiTenantContext<AppTenantInfo> _previous;
    private IMultiTenantContextAccessor<AppTenantInfo> Accessor =>
        _services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
    private IMultiTenantContextSetter Setter => _services.GetRequiredService<IMultiTenantContextSetter>();
    private string TenantId => Accessor.MultiTenantContext.TenantInfo?.Id
        ?? throw new InvalidOperationException("No fixture tenant is selected.");
    private IUploadSnapshotStore Snapshots => _scope.ServiceProvider.GetRequiredService<IUploadSnapshotStore>();
    internal IStorageService Storage => _scope.ServiceProvider.GetRequiredService<IStorageService>();
    internal IQuotaService Quota { get; } = Substitute.For<IQuotaService>();
    internal IReadOnlyList<IIntegrationEvent> Events => _outbox.Events;
    internal Inspection Scanner { get; }

    internal UploadFilenameFixture()
    {
        var catalog = Substitute.For<IMultiTenantStore<AppTenantInfo>>();
        foreach (var tenant in new[] { Tenant, OtherTenant })
        {
            catalog.GetAsync(tenant).Returns(Active(tenant));
            Quota.CheckAsync(tenant, QuotaResource.StorageBytes, Arg.Any<long>(), Arg.Any<CancellationToken>())
                .Returns(QuotaCheckResult.Unlimited(QuotaResource.StorageBytes, 0));
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Files:PublicDelivery:EnableLocalUploadHttp"] = "true",
            ["Files:PublicDelivery:Origin"] = "https://files.example.test",
            ["Storage:Local:Retirement:ExclusiveManagedWriters"] = "true",
            ["QuotaOptions:Enabled"] = "true"
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMultiTenant<AppTenantInfo>();
        services.AddSingleton<IWebHostEnvironment>(new RelocationFixture.Host
        {
            EnvironmentName = "Development", WebRootPath = _root.FullName, ContentRootPath = _root.FullName
        });
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddSingleton(catalog).AddSingleton(_caller).AddSingleton(_identity);
        services.AddSingleton(Substitute.For<ICurrentUserInitializer>());
        services.AddSingleton(Quota).AddSingleton(_policies);
        services.AddScoped(_ => Open());
        services.AddGhaylStorage(configuration).AddManagedFileDelivery(configuration);
        _services = services.BuildServiceProvider(validateScopes: true);
        _scope = _services.CreateScope();
        _previous = Accessor.MultiTenantContext;
        Select(Tenant, Owner);
        Scanner = new Inspection(Storage);
        var app = new ApplicationBuilder(_services).UseManagedFileDelivery().UseLocalUploadProtection();
        app.Run(_ => throw new InvalidOperationException("A managed request escaped to static serving."));
        _pipeline = app.Build();
        Quota.ClearReceivedCalls();
    }

    private static AppTenantInfo Active(string tenant) =>
        new(tenant, tenant) { IsActive = true, ValidUpto = DateTime.UtcNow.AddYears(1) };

    internal void Select(string tenant, Guid actor)
    {
        Setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(Active(tenant));
        Claim[] claims =
        [
            new(ClaimTypes.NameIdentifier, actor.ToString("D")),
            new(ClaimConstants.Tenant, tenant),
            new(ClaimConstants.Expiration, DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds()
                .ToString(CultureInfo.InvariantCulture))
        ];
        _caller.IsAuthenticated().Returns(true);
        _caller.GetUserId().Returns(actor);
        _caller.GetTenant().Returns(tenant);
        _caller.GetUserClaims().Returns(claims);
        _identity.ValidateAsync(Arg.Any<FileGrantSubject>(), Arg.Any<CancellationToken>())
            .Returns(new ClaimsPrincipal(new ClaimsIdentity(claims, "Fixture")));
    }

    private FilesDbContext Open() =>
        _rows.Open(TenantId, new AuditableEntitySaveChangesInterceptor(_caller, TimeProvider.System));

    internal Task InitializeAsync() => _rows.InitializeAsync();

    internal async Task<FileAsset> RowAsync(Guid id) =>
        Assert.IsType<FileAsset>(await _rows.ReadAsync(TenantId, id));

    internal async Task<FileAsset?> IncludingDeletedAsync(Guid id)
    {
        using var db = Open();
        return await db.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete]).AsNoTracking()
            .SingleOrDefaultAsync(file => file.Id == id, Stop);
    }

    internal async Task AssertEmptyAsync()
    {
        using var db = Open();
        Assert.False(await db.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete]).AnyAsync(Stop));
        Assert.Empty(_root.EnumerateFiles("*", SearchOption.AllDirectories));
        Assert.Empty(Quota.ReceivedCalls());
        Assert.Empty(Scanner.Keys);
        Assert.Empty(Events);
    }

    internal async Task<PresignedUploadResponse> RequestAsync(string name, bool validate = true,
        IStorageService? signer = null)
    {
        using var db = Open();
        var command = new RequestUploadUrlCommand("MyFiles", null, name, "image/png", Body.Length,
            Visibility.Private, "Document");
        var handler = new RequestUploadUrlCommandHandler(db, signer ?? Storage, _policies, Quota, _caller, _options);
        var validation = new ValidationBehavior<RequestUploadUrlCommand, PresignedUploadResponse>(
            [new RequestUploadUrlCommandValidator()]);
        return validate ? await validation.Handle(command, handler.Handle, Stop) : await handler.Handle(command, Stop);
    }

    private DefaultHttpContext CreateHttpContext(Uri url, string method)
    {
        var context = new DefaultHttpContext { RequestServices = _services, RequestAborted = Stop };
        context.Request.Method = method;
        context.Request.Path = url.AbsolutePath;
        context.Request.QueryString = new QueryString(url.Query);
        context.Features.GetRequiredFeature<IHttpRequestFeature>().RawTarget = url.PathAndQuery;
        return context;
    }

    internal async Task<int> PutAsync(PresignedUploadResponse grant, byte[] bytes)
    {
        Assert.Equal("/_ghayl/upload", grant.UploadUrl.AbsolutePath);
        Assert.Equal(Media, grant.RequiredHeaders["Content-Type"]);
        using var source = new MemoryStream(bytes, writable: false);
        var context = CreateHttpContext(grant.UploadUrl, HttpMethods.Put);
        context.Request.ContentType = grant.RequiredHeaders["Content-Type"];
        context.Request.ContentLength = bytes.Length;
        context.Request.Body = source;
        await _pipeline(context);
        Assert.False(context.Request.QueryString.HasValue);
        return context.Response.StatusCode;
    }

    private FileStorageRelocator Mover(FilesDbContext db) =>
        new(db, Storage, _outbox, Accessor, _rows.Logger, Snapshots,
            _scope.ServiceProvider.GetRequiredService<IUploadRetirementStore>(), scanner: Scanner);

    internal async Task<FileAssetDto> CompleteAsync(Guid id)
    {
        using var db = Open();
        var handler = new FinalizeUploadCommandHandler(db, Storage, Scanner, Quota, _outbox, _caller, Mover(db),
            NullLogger<FinalizeUploadCommandHandler>.Instance, _policies, Snapshots, _options);
        return await handler.Handle(new(id), Stop);
    }

    internal async Task<FileAssetDto> MetadataAsync(Guid id)
    {
        using var db = Open();
        var handler = new GetFileMetadataQueryHandler(db, _policies, _caller, Storage);
        return await handler.Handle(new(id), Stop);
    }

    internal async Task<Uri> IssueAsync(Guid id)
    {
        using var db = Open();
        var grants = _scope.ServiceProvider.GetRequiredService<FileDownloadGrants>();
        var handler = new GetFileDownloadUrlQueryHandler(db, Storage, _policies, _caller, _options, grants);
        var ticket = await handler.Handle(new(id), Stop);
        Assert.Equal("/_ghayl/file", ticket.Url.AbsolutePath);
        return ticket.Url;
    }

    internal async Task AssertReadAsync(Uri url, byte[] expected, string? tenantHeader = null)
    {
        using var output = new MemoryStream();
        var context = CreateHttpContext(url, HttpMethods.Get);
        if (tenantHeader is not null)
            context.Request.Headers[MultitenancyConstants.Identifier] = tenantHeader;
        context.Response.Body = output;
        await _pipeline(context);
        if (expected.Length == 0)
        {
            Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
            Assert.False(context.Response.Headers.ContainsKey("Content-Disposition"));
        }
        else
        {
            Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
            Assert.Equal(Media, context.Response.ContentType);
            Assert.Equal(expected.LongLength, context.Response.ContentLength);
        }

        Assert.Equal(expected, output.ToArray());
    }

    internal async Task<FileAssetDto> MoveAsync(Guid id, Visibility visibility)
    {
        using var db = Open();
        var handler = new ChangeFileVisibilityCommandHandler(db, _policies, _caller, Storage, Mover(db));
        return await handler.Handle(new(id, visibility), Stop);
    }

    internal async Task DeleteAsync(Guid id)
    {
        using var db = Open();
        var handler = new DeleteFileCommandHandler(db, _policies, _caller);
        await handler.Handle(new(id), Stop);
    }

    internal async Task<CleanupResult> CleanAsync(FileAsset selection, bool deleted, int days)
    {
        using var db = Open();
        var clock = _rows.Clock;
        clock.Offset = TimeSpan.FromDays(days);
        var settings = _rows.Settings();
        settings.EnforcedSinceUtc = clock.Origin.AddDays(-1);
        settings.ClockSkewAllowance = TimeSpan.FromMinutes(2);
        var evidence = new CompletedUploadEvidence(Storage, Accessor, Options.Create(settings), clock);
        var now = clock.GetUtcNow();
        var worker = new FileCleanupWorker(db, TenantId, Accessor, Storage, Snapshots, evidence, now,
            now.AddDays(-_options.Value.SoftDeleteRetentionDays));
        return await worker.ProcessAsync(selection, deleted, Stop);
    }

    internal async Task<FileAsset> SeedHistoricalAsync()
    {
        using var db = Open();
        var id = _rows.Id;
        var leaf = new string('_', 251) + ".PdF";
        var key = $"tenants/{Tenant}/myfiles/2023/07/{id:N}/{leaf}";
        var file = FileAsset.CreatePending(id, "MyFiles", null, new string('\u0633', 251) + ".PdF", leaf, Media,
            Body.Length, key, Visibility.Private, Owner.ToString("D"), DateTimeOffset.UtcNow.AddMinutes(10));
        file.MarkAvailable(Body.Length, ScanStatus.Clean);
        db.FileAssets.Add(file);
        await db.SaveChangesAsync(Stop);
        var path = Path.GetFullPath(key, _root.FullName);
        Assert.StartsWith(_root.FullName + Path.DirectorySeparatorChar, path, StringComparison.Ordinal);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, Body, Stop);
        return file;
    }

    public void Dispose()
    {
        Setter.MultiTenantContext = _previous;
        _scope.Dispose();
        _services.Dispose();
        _rows.Dispose();
        Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), _root.Parent?.FullName);
        Assert.False(_root.Attributes.HasFlag(FileAttributes.ReparsePoint));
        _root.Delete(recursive: true);
    }

    private sealed class Journal : IOutboxWriter
    {
        internal List<IIntegrationEvent> Events { get; } = [];

        public Task AddAsync(IIntegrationEvent @event, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            Events.Add(@event);
            return Task.CompletedTask;
        }
    }

    internal sealed class Inspection(IStorageService storage) : IContentBoundFileScanner
    {
        internal List<string> Keys { get; } = [];
        internal byte[] Expected { get; set; } = Body;
        internal ScanStatus Verdict { get; set; } = ScanStatus.Clean;

        public ValueTask<ScanStatus> ScanAsync(string storageKey, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("A digest-bound scan was required.");

        public async ValueTask<ScanStatus> ScanAsync(string storageKey, ReadOnlyMemory<byte> expectedSha256,
            CancellationToken cancellationToken = default)
        {
            var read = await storage.DownloadAsync(storageKey, cancellationToken);
            Assert.NotNull(read);
            using var stream = read.Stream;
            using var bytes = new MemoryStream();
            await stream.CopyToAsync(bytes, cancellationToken);
            Assert.Equal(Expected, bytes.ToArray());
            Assert.Equal(SHA256.HashData(Expected), expectedSha256.ToArray());
            Keys.Add(storageKey);
            return Verdict;
        }
    }
}
