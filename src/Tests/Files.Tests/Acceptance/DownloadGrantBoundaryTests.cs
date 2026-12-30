using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Services.Delivery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;

namespace Files.Tests.Acceptance;

public sealed class DownloadGrantBoundaryTests
{
    private const string Route = "/_ghayl/file";
    private readonly EphemeralDataProtectionProvider _provider = new();
    private readonly DateTimeOffset _deadline = TimeProvider.System.GetUtcNow().AddMinutes(15);

    [Fact]
    public void AnIssuedGrantSurvivesReconstructionInTheSameApplication()
    {
        var input = Example();
        var url = Issue(input);
        var request = RequestFor(url);
        var restored = Reader(_provider).Redeem(request);

        Assert.Equal(input, restored);
        Assert.Equal(nameof(FileGrant), input.ToString());
        AssertScrubbed(request);
    }

    [Fact]
    public void NoConfiguredProviderMeansNoGrantEvenForAnOtherwiseValidRequest()
    {
        var request = RequestFor(Issue(Example()));

        Assert.Null(Reader(null).Redeem(request));
        AssertScrubbed(request);
    }

    [Fact]
    public void AReaderWithItsOwnKeyRingDeniesTheRequestAndClearsItsTarget()
    {
        var request = RequestFor(Issue(Example()));
        var other = Reader(new EphemeralDataProtectionProvider());

        Assert.Null(other.Redeem(request));
        AssertScrubbed(request);
    }

    [Theory]
    [InlineData("A")] // Incomplete encoding.
    [InlineData("AB")] // Decodes to a byte whose canonical representation differs.
    [InlineData("")]
    public void InvalidEncodingsAreDiscardedBeforeDispatch(string encoded)
    {
        var request = RequestFor(new Uri(Route + "?grant=" + encoded, UriKind.Relative));

        Assert.Null(Reader(_provider).Redeem(request));
        AssertScrubbed(request);
    }

    [Fact]
    public void UnparseableProtectedContentIsDiscarded()
    {
        var writer = _provider.CreateProtector("GhaylStack.Modules.Files.Download", "v1")
            .ToTimeLimitedDataProtector();
        var payload = writer.Protect("incomplete"u8.ToArray(), _deadline);
        var request = RequestFor(new Uri(Route + "?grant=" + WebEncoders.Base64UrlEncode(payload), UriKind.Relative));

        Assert.Null(Reader(_provider).Redeem(request));
        AssertScrubbed(request);
    }

    [Fact]
    public void IssuanceRequiresProtectionAndAFutureDeadline()
    {
        var input = Example();
        Assert.Null(Reader(null).Issue(input));
        Assert.Null(Reader(_provider).Issue(input with
        {
            Subject = input.Subject with { ExpiresAt = DateTimeOffset.UnixEpoch }
        }));
    }

    [Fact]
    public void OversizedMetadataNeverProducesAnUnusableLink()
    {
        Assert.Null(Reader(_provider).Issue(Example() with { Revision = new string('r', 4096) }));
    }

    private FileGrant Example()
    {
        var subject = new FileGrantSubject("alpha", "reader", "alpha", null, null, null, null, _deadline);
        return new FileGrant(subject, "storage-item", "revision-1", Inline: false);
    }

    private Uri Issue(FileGrant input)
    {
        var issued = Reader(_provider).Issue(input);
        Assert.NotNull(issued);
        Assert.Equal(_deadline, issued.ExpiresAt);
        Assert.False(issued.Url.IsAbsoluteUri);
        return issued.Url;
    }

    private static FileGrantCodec Reader(IDataProtectionProvider? provider) =>
        new(provider, new ManagedFileDeliveryOptions(), TimeProvider.System);

    private static HttpRequest RequestFor(Uri relative)
    {
        var raw = relative.OriginalString;
        Assert.StartsWith(Route + "?grant=", raw, StringComparison.Ordinal);
        var context = new DefaultHttpContext();
        context.Request.Path = Route;
        context.Request.QueryString = new QueryString(raw[Route.Length..]);
        context.Features.GetRequiredFeature<IHttpRequestFeature>().RawTarget = raw;
        return context.Request;
    }

    private static void AssertScrubbed(HttpRequest request)
    {
        Assert.False(request.QueryString.HasValue);
        Assert.Equal(Route, request.HttpContext.Features.GetRequiredFeature<IHttpRequestFeature>().RawTarget);
    }
}
