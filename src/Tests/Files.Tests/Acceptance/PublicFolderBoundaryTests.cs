using GhaylStack.Framework.Core;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.DTOs;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Services.Delivery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using NSubstitute;
using Xunit;

namespace Files.Tests.Acceptance;

public sealed class PublicFolderBoundaryTests
{
    private const string Stem = "09af73fd37be421fabc098760a12e001_badge";
    private const string Key = "public/uploads/crest/" + Stem + ".png";
    private const string Path = "/" + Key;
    private const string Prefix = "images/edge";
    private const int Limit = 5 * 1024 * 1024;
    private const string Png = "image/png";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [StoredName("Crest")]
    private abstract class CrestBadge;

    [StoredName("crest")]
    private abstract class CampaignBadge;

    [Fact]
    public void Registration_reports_the_missing_input()
    {
        var configuration = new ConfigurationBuilder().Build();
        Assert.Throws<ArgumentNullException>("services",
            () => ManagedFileDeliveryExtensions.AddManagedFileDelivery(null!, configuration));
        Assert.Throws<ArgumentNullException>("configuration",
            () => new ServiceCollection().AddManagedFileDelivery(null!));
        Assert.Throws<ArgumentNullException>("services",
            () => ManagedFileDeliveryExtensions.AddPublicBrandImage<CrestBadge>(null!));
        Assert.Throws<ArgumentNullException>("app",
            () => ManagedFileDeliveryExtensions.UseManagedFileDelivery(null!));
    }

    [Theory]
    [InlineData("../elsewhere", null)]
    [InlineData(null, "file:///untrusted")]
    public void Invalid_delivery_settings_fail_when_options_are_materialized(string? prefix, string? origin)
    {
        var configuration = Configuration(prefix, origin);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions();
        services.AddManagedFileDelivery(configuration);
        using var root = services.BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() => root.GetRequiredService<IOptions<ManagedFileDeliveryOptions>>().Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void An_unset_delivery_origin_can_use_the_configured_application_origin(string? origin)
    {
        const string fallback = "https://images.example.test";
        var configuration = Configuration(Prefix, origin);
        configuration["OriginOptions:OriginUrl"] = fallback;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions();
        services.AddManagedFileDelivery(configuration);
        using var root = services.BuildServiceProvider();
        var options = root.GetRequiredService<IOptions<ManagedFileDeliveryOptions>>().Value;
        Assert.Equal(Prefix, options.PathPrefix);
        Assert.Equal(fallback, options.Origin);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task A_missing_or_ambiguous_public_registration_is_closed(bool register, bool competing)
    {
        var exchange = new Exchange { Register = register, Competing = competing };
        await exchange.Send(Token);
        exchange.AssertClosed();
    }

    [Theory]
    [InlineData("GET", null, false)]
    [InlineData("GET", Prefix, true)]
    [InlineData("HEAD", Prefix, false)]
    public async Task One_distinct_model_exposes_a_validated_object_at_the_configured_path(
        string method, string? prefix, bool duplicate)
    {
        Assert.Equal("crest", StorageUploadKeys.FolderFor<CrestBadge>());
        Assert.Equal(StorageUploadKeys.FolderFor<CrestBadge>(), StorageUploadKeys.FolderFor<CampaignBadge>());
        var exchange = new Exchange { PrefixPath = prefix, Duplicate = duplicate };
        var requestPath = prefix == null ? Path : $"/{prefix}{Path}";
        await exchange.Send(Token, method, requestPath);

        exchange.AssertDelivered(method == "HEAD" ? [] : exchange.Data, exchange.Data.Length);
        Assert.Equal(requestPath, exchange.Context.Request.Path.Value);
        Assert.Equal(requestPath, exchange.Context.Features.GetRequiredFeature<IHttpRequestFeature>().RawTarget);
        Assert.Equal(method, exchange.Context.Request.Method);
        exchange.AssertLookup(Key);
    }

    [Theory]
    [InlineData("POST", Path)]
    [InlineData("PUT", Path)]
    [InlineData("DELETE", Path)]
    [InlineData("GET", "/public/uploads/crest/" + Stem + ".svg")]
    [InlineData("GET", "/public/uploads/crest/" + Stem + ".gif")]
    [InlineData("GET", "/public/uploads/Crest/" + Stem + ".png")]
    [InlineData("GET", "/public/uploads/crestbadge/" + Stem + ".png")]
    [InlineData("GET", "/public/uploads/roles/" + Stem + ".png")]
    [InlineData("GET", "/public/uploads/crest/not-issued.png")]
    [InlineData("GET", "/public/uploads/crest/09AF73FD37BE421FABC098760A12E001_badge.png")]
    [InlineData("GET", "/public/uploads/crest/sub/" + Stem + ".png")]
    [InlineData("GET", "/public/uploads//crest/" + Stem + ".png")]
    public async Task The_managed_route_does_not_fall_through_on_bad_methods_folders_or_names(string method, string path)
    {
        var exchange = new Exchange();
        await exchange.Send(Token, method, path);
        exchange.AssertClosed();
    }

    [Theory]
    [InlineData("/public/uploads/%63rest/" + Stem + ".png")]
    [InlineData("/public/uploads/crest%2F" + Stem + ".png")]
    [InlineData("/public/uploads/other/../crest/" + Stem + ".png")]
    public async Task A_normalized_path_does_not_hide_a_noncanonical_raw_target(string rawTarget)
    {
        var exchange = new Exchange();
        await exchange.Send(Token, raw: rawTarget);
        exchange.AssertClosed();
    }

    [Theory]
    [InlineData("/unrelated/status")]
    [InlineData("/uploads/crest/" + Stem + ".png")]
    public async Task Unmanaged_paths_reach_the_next_handler_without_provider_access(string path)
    {
        var exchange = new Exchange();
        await exchange.Send(Token, path: path);
        Assert.Equal(1, exchange.Fallbacks);
        Assert.Equal(StatusCodes.Status204NoContent, exchange.Context.Response.StatusCode);
        Assert.Empty(exchange.Storage.ReceivedCalls());
    }

    [Theory]
    [InlineData("png", Png)]
    [InlineData("jpg", "image/jpeg")]
    [InlineData("jpeg", "image/jpeg")]
    [InlineData("ico", "image/x-icon")]
    [InlineData("ico", "image/vnd.microsoft.icon")]
    public async Task The_extension_mime_pair_and_signature_must_agree(string extension, string mime)
    {
        var exchange = new Exchange
        {
            Data = Image(extension), MetadataType = mime, ContentType = mime, FileName = $"{Stem}.{extension}"
        };
        var key = $"public/uploads/crest/{exchange.FileName}";
        await exchange.Send(Token, path: "/" + key);
        exchange.AssertDelivered(exchange.Data, exchange.Data.Length);
        exchange.AssertLookup(key);
    }

    [Theory]
    [InlineData(null, Png)]
    [InlineData(0L, Png)]
    [InlineData(-1L, Png)]
    [InlineData(Limit + 1L, Png)]
    [InlineData(12L, "image/jpeg")]
    [InlineData(12L, "text/plain")]
    [InlineData(12L, "application/octet-stream")]
    public async Task Invalid_provider_metadata_never_starts_a_body_download(long? size, string mime)
    {
        var exchange = new Exchange { MissingMetadata = size == null, Size = size, MetadataType = mime };
        await exchange.Send(Token);
        exchange.AssertRejected();
        Assert.Equal(["head " + Key], exchange.Operations);
        Assert.Single(exchange.Storage.ReceivedCalls());
    }

    [Fact]
    public async Task A_one_byte_object_passes_metadata_admission_but_cannot_contain_a_png_signature()
    {
        var exchange = new Exchange { Data = [137] };
        await exchange.Send(Token);
        exchange.AssertRejected();
        exchange.AssertLookup(Key);
    }

    [Fact]
    public async Task Mime_comparison_ignores_letter_case()
    {
        var exchange = new Exchange { MetadataType = "IMAGE/PNG" };
        await exchange.Send(Token);
        exchange.AssertDelivered(exchange.Data, exchange.Data.Length);
        exchange.AssertLookup(Key);
    }

    [Theory]
    [InlineData("jpg", "image/jpeg")]
    [InlineData("jpeg", "image/jpeg")]
    [InlineData("ico", "image/x-icon")]
    public async Task A_valid_png_signature_cannot_admit_an_unrelated_image_format(string extension, string mime)
    {
        var exchange = new Exchange
        {
            MetadataType = mime,
            ContentType = mime,
            FileName = $"{Stem}.{extension}"
        };
        var key = $"public/uploads/crest/{exchange.FileName}";
        await exchange.Send(Token, path: "/" + key);
        exchange.AssertRejected();
        exchange.AssertLookup(key);
    }

    [Fact]
    public async Task The_maximum_allowed_size_is_inclusive()
    {
        var data = new byte[Limit];
        Image("png").CopyTo(data, 0);
        var exchange = new Exchange { Data = data };
        await exchange.Send(Token);
        exchange.AssertDelivered(data, Limit);
        exchange.AssertLookup(Key);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("unreadable")]
    [InlineData("wrong-name")]
    [InlineData("wrong-mime")]
    [InlineData("no-length")]
    [InlineData("wrong-length")]
    [InlineData("truncated")]
    [InlineData("extra")]
    public async Task A_failed_download_check_cannot_emit_a_partial_body(string defect)
    {
        var exchange = new Exchange
        {
            MissingDownload = defect == "missing",
            Unreadable = defect == "unreadable",
            FileName = defect == "wrong-name" ? "different.png" : Stem + ".png",
            ContentType = defect == "wrong-mime" ? "text/html" : Png,
            MissingLength = defect == "no-length",
            DeclaredLength = defect switch { "wrong-length" => 11, "truncated" => 13, "extra" => 11, _ => null },
            Size = defect switch { "truncated" => 13, "extra" => 11, _ => null }
        };
        await exchange.Send(Token);
        exchange.AssertRejected();
        exchange.AssertLookup(Key, hasStream: !exchange.MissingDownload);
    }

    [Theory]
    [InlineData("GET", null)]
    [InlineData("HEAD", null)]
    [InlineData("GET", "bytes=2-5")]
    public async Task Even_an_unserved_part_of_an_image_must_pass_the_signature_check(string method, string? range)
    {
        var exchange = new Exchange { Data = new byte[12] };
        await exchange.Send(Token, method, range: range);
        exchange.AssertRejected();
        exchange.AssertLookup(Key);
    }

    [Fact]
    public async Task Two_approved_icon_mime_values_still_cannot_represent_the_same_download()
    {
        var exchange = new Exchange
        {
            Data = Image("ico"), FileName = Stem + ".ico",
            MetadataType = "image/x-icon", ContentType = "image/vnd.microsoft.icon"
        };
        var key = "public/uploads/crest/" + Stem + ".ico";
        await exchange.Send(Token, path: "/" + key);
        exchange.AssertRejected();
        exchange.AssertLookup(key);
    }

    [Fact]
    public async Task A_single_range_returns_only_the_requested_bytes()
    {
        var exchange = new Exchange();
        await exchange.Send(Token, range: "bytes=2-5");
        exchange.AssertDelivered(exchange.Data[2..6], 4, StatusCodes.Status206PartialContent);
        Assert.Equal("bytes 2-5/12", exchange.Context.Response.Headers.ContentRange.ToString());
        exchange.AssertLookup(Key);
    }

    [Fact]
    public async Task An_out_of_bounds_range_announces_the_full_size_without_a_body()
    {
        var exchange = new Exchange();
        await exchange.Send(Token, range: "bytes=20-");
        exchange.AssertRejected(StatusCodes.Status416RangeNotSatisfiable);
        Assert.Equal("bytes */12", exchange.Context.Response.Headers.ContentRange.ToString());
        exchange.AssertLookup(Key);
    }

    [Theory]
    [InlineData("head")]
    [InlineData("download")]
    public async Task A_provider_failure_never_discloses_diagnostics_or_reaches_the_next_handler(string failure)
    {
        var exchange = new Exchange { Failure = failure };
        await exchange.Send(Token);
        exchange.AssertRejected(StatusCodes.Status503ServiceUnavailable);
        Assert.All(exchange.Context.Response.Headers, header =>
            Assert.DoesNotContain("synthetic-provider-detail", header.Value.ToString(), StringComparison.Ordinal));
        Assert.Equal(failure == "head" ? 1 : 2, exchange.Operations.Count);
    }

    [Fact]
    public async Task A_client_abort_during_download_cancels_the_same_token_passed_to_metadata()
    {
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var exchange = new Exchange { OnDownload = abort.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exchange.Send(abort.Token));
        Assert.True(exchange.DownloadToken.IsCancellationRequested);
        exchange.AssertLookup(Key, hasStream: false);
        Assert.Empty(exchange.Body);
        Assert.Equal(0, exchange.Fallbacks);
    }

    [Fact]
    public async Task A_client_abort_reaches_the_active_provider_call()
    {
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var exchange = new Exchange { OnHead = abort.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exchange.Send(abort.Token));
        Assert.True(exchange.HeadToken.IsCancellationRequested);
        Assert.NotEqual(abort.Token, exchange.HeadToken);
        Assert.Equal(["head " + Key], exchange.Operations);
        Assert.Empty(exchange.Body);
        Assert.Equal(0, exchange.Fallbacks);
    }

    private static byte[] Image(string extension) => extension switch
    {
        "png" => [137, 80, 78, 71, 13, 10, 26, 10, 1, 2, 3, 4],
        "ico" => [0, 0, 1, 0, 1, 0, 16, 16, 0, 0, 1, 0],
        "jpg" or "jpeg" => [255, 216, 255, 224, 0, 16, 74, 70, 73, 70, 255, 217],
        _ => throw new ArgumentOutOfRangeException(nameof(extension))
    };

    private static IConfigurationRoot Configuration(string? prefix, string? origin = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Files:PublicDelivery:PathPrefix"] = prefix,
            ["Files:PublicDelivery:Origin"] = origin
        }).Build();

    // A sequential provider cannot expose Length or rewind after signature inspection.
    private sealed class SequentialBody(byte[] bytes, bool readable, Action disposed) : MemoryStream(bytes, writable: false)
    {
        public override bool CanRead => readable && base.CanRead;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            disposed();
            base.Dispose(disposing);
        }
    }

    private sealed class Exchange
    {
        public bool Register { get; init; } = true;
        public bool Competing { get; init; }
        public bool Duplicate { get; init; }
        public string? PrefixPath { get; init; }
        public string FileName { get; init; } = Stem + ".png";
        public byte[] Data { get; init; } = Image("png");
        public bool MissingMetadata { get; init; }
        public long? Size { get; init; }
        public string MetadataType { get; init; } = Png;
        public bool MissingDownload { get; init; }
        public bool MissingLength { get; init; }
        public long? DeclaredLength { get; init; }
        public string ContentType { get; init; } = Png;
        public bool Unreadable { get; init; }
        public string? Failure { get; init; }
        public Action? OnHead { get; init; }
        public Action? OnDownload { get; init; }

        public IStorageService Storage { get; } = Substitute.For<IStorageService>();
        public DefaultHttpContext Context { get; } = new();
        public List<string> Operations { get; } = [];
        public CancellationToken HeadToken { get; private set; }
        public CancellationToken DownloadToken { get; private set; }
        public int Fallbacks { get; private set; }
        public byte[] Body { get; private set; } = [];
        private bool streamDisposed;

        public async Task Send(CancellationToken cancellation, string method = "GET", string path = Path,
            string? raw = null, string? range = null)
        {
            Storage.HeadObjectAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(call => Head(call.Arg<string>(), call.Arg<CancellationToken>()));
            Storage.DownloadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(call => Download(call.Arg<string>(), call.Arg<CancellationToken>()));
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddOptions();
            services.AddScoped(_ => Storage);
            Assert.Same(services, services.AddManagedFileDelivery(Configuration(PrefixPath)));
            if (Register)
                Assert.Same(services, services.AddPublicBrandImage<CrestBadge>());
            if (Duplicate)
                services.AddPublicBrandImage<CrestBadge>();
            if (Competing)
                services.AddPublicBrandImage<CampaignBadge>();

            using var root = services.BuildServiceProvider(validateScopes: true);
            using var scope = root.CreateScope();
            var app = new ApplicationBuilder(root);
            Assert.Same(app, app.UseManagedFileDelivery());
            app.Run(http =>
            {
                Fallbacks++;
                http.Response.StatusCode = StatusCodes.Status204NoContent;
                return Task.CompletedTask;
            });

            using var response = new MemoryStream();
            Context.RequestServices = scope.ServiceProvider;
            Context.Request.Method = method;
            Context.Request.Path = path;
            Context.Features.GetRequiredFeature<IHttpRequestFeature>().RawTarget = raw ?? path;
            Context.RequestAborted = cancellation;
            if (range != null)
                Context.Request.Headers.Range = range;
            Context.Response.Body = response;
            try
            {
                await app.Build()(Context).ConfigureAwait(true);
            }
            finally
            {
                Body = response.ToArray();
            }
        }

        private Task<StoredObjectMetadata?> Head(string key, CancellationToken cancellation)
        {
            Operations.Add("head " + key);
            HeadToken = cancellation;
            OnHead?.Invoke();
            cancellation.ThrowIfCancellationRequested();
            if (Failure == "head")
                throw new IOException("synthetic-provider-detail");
            return Task.FromResult<StoredObjectMetadata?>(MissingMetadata ? null :
                new StoredObjectMetadata(Size ?? Data.Length, MetadataType, DateTimeOffset.UnixEpoch, null));
        }

        private Task<FileDownloadResponse?> Download(string key, CancellationToken cancellation)
        {
            Operations.Add("download " + key);
            DownloadToken = cancellation;
            OnDownload?.Invoke();
            cancellation.ThrowIfCancellationRequested();
            if (Failure == "download")
                throw new IOException("synthetic-provider-detail");
            if (MissingDownload)
                return Task.FromResult<FileDownloadResponse?>(null);

            var stream = new SequentialBody(Data, !Unreadable, () => streamDisposed = true);
            return Task.FromResult<FileDownloadResponse?>(new FileDownloadResponse
            {
                FileName = FileName,
                ContentType = ContentType,
                ContentLength = MissingLength ? null : DeclaredLength ?? Data.Length,
                Stream = stream
            });
        }

        public void AssertClosed()
        {
            AssertRejected();
            Assert.Empty(Operations);
            Assert.Empty(Storage.ReceivedCalls());
        }

        public void AssertRejected(int status = StatusCodes.Status404NotFound)
        {
            Assert.Equal(status, Context.Response.StatusCode);
            Assert.Empty(Body);
            Assert.Equal(0, Fallbacks);
        }

        public void AssertLookup(string key, bool hasStream = true)
        {
            Assert.Equal(["head " + key, "download " + key], Operations);
            Assert.Equal(2, Storage.ReceivedCalls().Count());
            Assert.True(HeadToken.CanBeCanceled);
            Assert.NotEqual(Context.RequestAborted, HeadToken);
            Assert.Equal(HeadToken, DownloadToken);
            if (hasStream)
                Assert.True(streamDisposed);
        }

        public void AssertDelivered(byte[] expected, long length, int status = StatusCodes.Status200OK)
        {
            var response = Context.Response;
            Assert.Equal(status, response.StatusCode);
            Assert.Equal(ContentType, response.ContentType);
            Assert.Equal(length, response.ContentLength);
            Assert.Equal("inline", ContentDispositionHeaderValue.Parse(response.Headers.ContentDisposition.ToString())
                .DispositionType.Value);
            Assert.Equal("bytes", response.Headers.AcceptRanges.ToString());
            Assert.Contains("no-store", response.Headers.CacheControl.ToString(), StringComparison.OrdinalIgnoreCase);
            Assert.Equal("nosniff", response.Headers.XContentTypeOptions.ToString());
            Assert.Equal(expected, Body);
            Assert.Equal(0, Fallbacks);
        }
    }
}
