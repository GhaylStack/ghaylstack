using GhaylStack.Framework.Core;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage.DTOs;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Services.Delivery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Files.Tests.Services;

[StoredName("Brand")]
public sealed class PublicBrandImagesTests
{
    private const string Name = "55178788c9bd41e1b0864d37b92532dc_emblem.png";
    private const string Key = "public/uploads/brand/" + Name;
    private const int MaxBytes = 5 * 1024 * 1024;
    private static readonly byte[] Png = Convert.FromHexString("89504E470D0A1A0A2021222324252627");
    private readonly IStorageService _objects = Substitute.For<IStorageService>();

    [Theory]
    [InlineData(".png", "image/png", "89504E470D0A1A0A2021222324252627")]
    [InlineData(".JPG", "image/jpeg", "FFD8FF01")]
    [InlineData(".jpeg", "image/jpeg", "FFD8FF0203040506070809")]
    [InlineData(".ico", "image/x-icon", "000001000100")]
    [InlineData(".ico", "image/vnd.microsoft.icon", "000001000100")]
    public async Task Registered_images_are_verified_from_the_start_and_served_inline(
        string extension, string mime, string hex)
    {
        ArgumentNullException.ThrowIfNull(mime);
        var bytes = Convert.FromHexString(hex);
        var key = Key[..^4] + extension;
        using var source = new MemoryStream(bytes, writable: false) { Position = bytes.Length };
        Head(key, bytes.Length, mime.ToUpperInvariant());
        Download(key, source, bytes.Length, mime);

        var (response, body) = await RequestAsync(key);

        response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        response.ContentType.ShouldBe(mime);
        response.ContentLength.ShouldBe(bytes.Length);
        response.Headers.ContentDisposition.ToString().ShouldBe("inline");
        response.Headers.AcceptRanges.ToString().ShouldBe("bytes");
        response.Headers.CacheControl.ToString().ShouldContain("no-store");
        response.Headers.XContentTypeOptions.ToString().ShouldBe("nosniff");
        body.ShouldBe(bytes);
        source.CanRead.ShouldBeFalse();
    }

    [Theory]
    [InlineData("public/uploads/brand/logo.png")]
    [InlineData("public/uploads/brand/nested/" + Name)]
    [InlineData("private/uploads/brand/" + Name)]
    [InlineData("public/uploads/other/" + Name)]
    [InlineData(Key + ".svg")]
    [InlineData(Key + ".gif")]
    [InlineData(Key, "POST")]
    [InlineData(Key, "GET", true)]
    public async Task Unknown_ambiguous_or_noncanonical_requests_stop_before_storage(
        string key, string method = "GET", bool ambiguous = false)
    {
        var result = await RequestAsync(key, method, ambiguous: ambiguous);

        AssertRejected(result);
        _objects.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task Encoded_spelling_of_an_issued_name_is_rejected_before_lookup()
    {
        const string encoded = "public/uploads/brand/55178788c9bd41e1b0864d37b92532dc_%65mblem.png";
        PathString decoded = "/" + encoded;
        decoded.Value.ShouldBe("/" + Key);

        AssertRejected(await RequestAsync(encoded));

        _objects.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null, "image/png")]
    [InlineData(-1, "image/png")]
    [InlineData(0, "image/png")]
    [InlineData(MaxBytes + 1, "image/png")]
    [InlineData(16, "image/jpeg")]
    [InlineData(16, "image/png; charset=utf-8")]
    public async Task Missing_invalid_or_incompatible_metadata_prevents_download(int? length, string mime)
    {
        Head(Key, length, mime);

        AssertRejected(await RequestAsync(Key));

        await _objects.Received(1).HeadObjectAsync(Key, Arg.Any<CancellationToken>());
        await _objects.DidNotReceive().DownloadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Disappearance_between_metadata_and_download_has_no_response_body()
    {
        Head(Key, Png.Length);
        _objects.DownloadAsync(Key, Arg.Any<CancellationToken>()).Returns((FileDownloadResponse?)null);

        AssertRejected(await RequestAsync(Key));

        await _objects.Received(1).DownloadAsync(Key, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("other.png", 16, "image/png", false)]
    [InlineData(Name, null, "image/png", false)]
    [InlineData(Name, 15, "image/png", false)]
    [InlineData(Name, 16, "image/jpeg", false)]
    [InlineData(Name, 16, "image/png", true)]
    public async Task Download_must_match_the_requested_object_and_be_readable(
        string name, int? length, string mime, bool closed)
    {
        using var source = new MemoryStream(Png, writable: false);
        if (closed)
        {
            await source.DisposeAsync();
        }

        Head(Key, Png.Length);
        Download(Key, source, length, mime, name);

        AssertRejected(await RequestAsync(Key));
        source.CanRead.ShouldBeFalse();
    }

    [Fact]
    public async Task Even_two_allowed_icon_media_types_must_agree()
    {
        const string icon = Key + ".ico";
        using var source = new MemoryStream([0, 0, 1, 0]);
        Head(icon, 4, "image/x-icon");
        Download(icon, source, 4, "image/vnd.microsoft.icon");

        AssertRejected(await RequestAsync(icon));
        source.CanRead.ShouldBeFalse();
    }

    [Theory]
    [InlineData(15, false)]
    [InlineData(16, true)]
    public async Task Seekable_source_requires_exact_length_and_a_valid_header_even_for_head(
        int declared, bool corrupt)
    {
        var bytes = Png.ToArray();
        if (corrupt)
        {
            bytes[0] = 0;
        }

        using var source = new MemoryStream(bytes);
        Head(Key, declared);
        Download(Key, source, declared);

        AssertRejected(await RequestAsync(Key, "HEAD"));
        source.CanRead.ShouldBeFalse();
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(12, 12)]
    [InlineData(100, 17)]
    public async Task Sequential_length_mismatch_rejects_even_a_valid_prefix_range(int actual, int consumed)
    {
        var bytes = new byte[actual];
        Png.AsSpan(0, Math.Min(actual, Png.Length)).CopyTo(bytes);
        using var source = new SequentialBody(bytes, 3);
        Head(Key, Png.Length);
        Download(Key, source, Png.Length);

        AssertRejected(await RequestAsync(Key, range: "bytes=0-2"));

        source.Consumed.ShouldBe(consumed);
        source.CanRead.ShouldBeFalse();
    }

    [Theory]
    [InlineData("GET", null, 200, null, "89504E470D0A1A0A2021222324252627")]
    [InlineData("GET", "bytes=6-10", 206, "bytes 6-10/16", "1A0A202122")]
    [InlineData("GET", "bytes=-3", 206, "bytes 13-15/16", "252627")]
    [InlineData("GET", "bytes=16-", 416, "bytes */16", "")]
    [InlineData("HEAD", "bytes=6-10", 206, "bytes 6-10/16", "")]
    public async Task Sequential_body_is_verified_to_eof_before_applying_the_requested_range(
        string method, string? range, int status, string? contentRange, string expectedHex)
    {
        using var source = new SequentialBody(Png, 3);
        Head(Key, Png.Length);
        Download(Key, source, Png.Length);

        var (response, body) = await RequestAsync(Key, method, range);

        response.StatusCode.ShouldBe(status);
        response.Headers.ContentRange.SingleOrDefault().ShouldBe(contentRange);
        var expected = Convert.FromHexString(expectedHex);
        response.ContentLength.ShouldBe(method == "HEAD" ? 5 : expected.Length);
        body.ShouldBe(expected);
        source.Consumed.ShouldBe(Png.Length);
        source.SawEof.ShouldBeTrue();
        source.CanRead.ShouldBeFalse();
    }

    [Fact]
    public async Task Exactly_five_mebibytes_is_accepted_in_bounded_reads()
    {
        var bytes = new byte[MaxBytes];
        Png.CopyTo(bytes, 0);
        bytes[^1] = 42;
        using var source = new SequentialBody(bytes, MaxBytes);
        Head(Key, MaxBytes);
        Download(Key, source, MaxBytes);

        var (response, body) = await RequestAsync(Key, range: "bytes=-1");

        response.StatusCode.ShouldBe(StatusCodes.Status206PartialContent);
        body.ShouldBe(new byte[] { 42 });
        source.Consumed.ShouldBe(MaxBytes);
        source.SawEof.ShouldBeTrue();
        source.LargestRead.ShouldBeLessThanOrEqualTo(64 * 1024);
        source.CanRead.ShouldBeFalse();
    }

    [Fact]
    public async Task Aborted_request_cancels_the_storage_lookup_instead_of_returning_a_provider_error()
    {
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        _objects.HeadObjectAsync(Key, Arg.Any<CancellationToken>())
            .Returns(call => Task.FromCanceled<StoredObjectMetadata?>(call.Arg<CancellationToken>()));

        await Should.ThrowAsync<OperationCanceledException>(() => RequestAsync(Key, aborted: aborted.Token));

        await _objects.Received(1).HeadObjectAsync(Key, Arg.Is<CancellationToken>(ct => ct.IsCancellationRequested));
        await _objects.DidNotReceive().DownloadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Provider_failure_does_not_fall_through_to_static_serving()
    {
        _objects.HeadObjectAsync(Key, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<StoredObjectMetadata?>(new IOException("test storage failure")));

        var (response, body) = await RequestAsync(Key);

        response.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        response.ContentLength.ShouldBe(0);
        response.Headers.CacheControl.ToString().ShouldContain("no-store");
        body.ShouldBeEmpty();
    }

    private void Head(string key, int? length, string mime = "image/png") =>
        _objects.HeadObjectAsync(key, Arg.Any<CancellationToken>()).Returns(
            length is int value ? new StoredObjectMetadata(value, mime, DateTimeOffset.UnixEpoch, null) : null);

    private void Download(string key, Stream source, int? length, string mime = "image/png", string? name = null) =>
        _objects.DownloadAsync(key, Arg.Any<CancellationToken>()).Returns(new FileDownloadResponse
        {
            Stream = source,
            FileName = name ?? Path.GetFileName(key),
            ContentLength = length,
            ContentType = mime
        });

    private async Task<(HttpResponse Response, byte[] Body)> RequestAsync(
        string key, string method = "GET", string? range = null, bool ambiguous = false,
        CancellationToken? aborted = null)
    {
        var services = new ServiceCollection().AddLogging()
            .AddManagedFileDelivery(new ConfigurationBuilder().Build())
            .AddPublicBrandImage<PublicBrandImagesTests>()
            .AddScoped(_ => _objects);
        if (ambiguous)
        {
            // A second registration for the same folder must make ownership ambiguous.
            services.AddSingleton<IPublicBrandFolder>(new PublicBrandFolder<PublicBrandImagesTests>());
        }

        await using var root = services.BuildServiceProvider();
        var pipeline = new ApplicationBuilder(root).UseManagedFileDelivery();
        pipeline.Run(_ => throw new InvalidOperationException("Unexpected static fallback."));
        using var output = new MemoryStream();
        var context = new DefaultHttpContext { RequestAborted = aborted ?? TestContext.Current.CancellationToken };
        context.Request.Method = method;
        // The HTTP server exposes both the original request target and a decoded Path.
        var target = "/" + key;
        context.Features.GetRequiredFeature<IHttpRequestFeature>().RawTarget = target;
        context.Request.Path = target;
        context.Request.Headers.Range = range;
        context.Response.Body = output;
        await pipeline.Build()(context);
        return (context.Response, output.ToArray());
    }

    private static void AssertRejected((HttpResponse Response, byte[] Body) result)
    {
        result.Response.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        result.Response.ContentLength.ShouldBe(0);
        result.Response.ContentType.ShouldBeNull();
        result.Response.Headers.ContentRange.ShouldBeEmpty();
        result.Response.Headers.ContentDisposition.ShouldBeEmpty();
        result.Response.Headers.CacheControl.ToString().ShouldContain("no-store");
        result.Body.ShouldBeEmpty();
    }

    private sealed class SequentialBody(byte[] bytes, int chunk) : MemoryStream(bytes, writable: false)
    {
        public override bool CanSeek => false;
        public int Consumed { get; private set; }
        public bool SawEof { get; private set; }
        public int LargestRead { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            LargestRead = Math.Max(LargestRead, buffer.Length);
            var count = await base.ReadAsync(buffer[..Math.Min(chunk, buffer.Length)], cancellationToken)
                .ConfigureAwait(false);
            Consumed += count;
            SawEof |= count == 0;
            return count;
        }
    }
}
