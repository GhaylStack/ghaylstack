using System.Net;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Web.Frontend;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Framework.Tests.Web;

public sealed class FrontendOriginResolverTests
{
    private const string Local = "http://localhost:5173";
    private const string OtherPort = "http://localhost:5174";
    private const string Application = "https://app.example.com";
    private const string Tenant = "https://tenant.example.com";
    private const string Forged = "https://evil.example.com";
    private const string BrokenEntry = "https;//app.example.com";

    private readonly IHttpContextAccessor requests = Substitute.For<IHttpContextAccessor>();

    public FrontendOriginResolverTests()
    {
        requests.HttpContext.Returns((HttpContext?)null);
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_ReturnCanonicalEntry_When_HeaderInAllowList()
    {
        SetOriginHeader(Local);
        var resolver = CreateResolver([Local, OtherPort]);

        resolver.ResolveForCurrentRequest().ShouldBe(Local);
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_MatchIgnoringTrailingSlash()
    {
        SetOriginHeader("http://localhost:5173/");
        var resolver = CreateResolver([Local]);

        resolver.ResolveForCurrentRequest().ShouldBe(Local);
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_ReturnCanonicalCasing_When_HeaderCasingDiffers()
    {
        SetOriginHeader("HTTP://LOCALHOST:5173");
        var resolver = CreateResolver([Local]);

        resolver.ResolveForCurrentRequest().ShouldBe(Local);
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_Reject_When_PortDiffers()
    {
        SetOriginHeader(OtherPort);
        var resolver = CreateResolver([Local]);

        var rejection = Should.Throw<CustomException>(() => resolver.ResolveForCurrentRequest());
        rejection.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_Reject_When_HeaderForged()
    {
        SetOriginHeader(Forged);
        var resolver = CreateResolver([Local]);

        var rejection = Should.Throw<CustomException>(() => resolver.ResolveForCurrentRequest());
        rejection.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        rejection.MessageKey.ShouldBe("Frontend.OriginNotAllowed");
        rejection.MessageArgs.ShouldBeEmpty();
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_FallBackToDefault_When_AllowListEmpty()
    {
        SetOriginHeader(Application);
        var resolver = CreateResolver([], Tenant);

        resolver.ResolveForCurrentRequest().ShouldBe(Tenant);
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_FallBackToDefault_When_EveryEntryIsUnparseable()
    {
        SetOriginHeader(Application);
        var resolver = CreateResolver([BrokenEntry], Tenant);

        resolver.ResolveForCurrentRequest().ShouldBe(Tenant);
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_Reject_When_OnlyOtherEntriesParse()
    {
        SetOriginHeader(Application);
        var resolver = CreateResolver([BrokenEntry, "https://admin.example.com"], Tenant);

        var rejection = Should.Throw<CustomException>(() => resolver.ResolveForCurrentRequest());
        rejection.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_ReturnConfiguredEntry_When_HeaderCarriesUserInfo()
    {
        SetOriginHeader("http://evil.com@localhost:5173");
        var resolver = CreateResolver([Local]);

        resolver.ResolveForCurrentRequest().ShouldBe(Local);
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_MatchIdnEntry_Against_PunycodeHeader()
    {
        SetOriginHeader("https://xn--bcher-kva.example");
        var resolver = CreateResolver(["https://bücher.example"]);

        resolver.ResolveForCurrentRequest().ShouldBe("https://bücher.example");
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_MatchDefaultPort_Written_Explicitly()
    {
        SetOriginHeader(Application);
        var resolver = CreateResolver(["https://app.example.com:443"]);

        resolver.ResolveForCurrentRequest().ShouldBe(Application);
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_FallBackToDefault_When_NoHeader()
    {
        SetOriginHeader(null);
        var resolver = CreateResolver([Local], Application);

        resolver.ResolveForCurrentRequest().ShouldBe(Application);
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_FallBackToDefault_When_NoHttpContext()
    {
        var resolver = CreateResolver([Local], Application);

        resolver.ResolveForCurrentRequest().ShouldBe(Application);
    }

    [Fact]
    public void ResolveDefault_Should_ReturnConfiguredDefault_TrailingSlashTrimmed()
    {
        var resolver = CreateResolver([], "https://app.example.com/");

        resolver.ResolveDefault().ShouldBe(Application);
    }

    [Fact]
    public void ResolveDefault_Should_Throw_When_DefaultIsEmptyString()
    {
        var resolver = CreateResolver([], string.Empty);

        var error = Should.Throw<CustomException>(() => resolver.ResolveDefault());
        error.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public void ResolveDefault_Should_NotFallBackToRequestHost_When_NothingConfigured()
    {
        SetRequestHost("https", "evil.example.com");
        var resolver = CreateResolver([]);

        var error = Should.Throw<CustomException>(() => resolver.ResolveDefault());
        error.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        error.Message.ShouldNotContain("evil.example.com");
    }

    [Fact]
    public void ResolveDefault_Should_Throw_When_NothingConfiguredAndNoRequest()
    {
        var resolver = CreateResolver([Local]);

        var error = Should.Throw<CustomException>(() => resolver.ResolveDefault());
        error.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_Throw_When_NoHeaderAndNoDefault()
    {
        SetOriginHeader(null);
        var resolver = CreateResolver([Local]);

        var error = Should.Throw<CustomException>(() => resolver.ResolveForCurrentRequest());
        error.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public void ResolveForCurrentRequest_Should_StillReject_ForgedHeader_When_NoDefault()
    {
        SetOriginHeader(Forged);
        var resolver = CreateResolver([Local], defaultOrigin: null);

        var rejection = Should.Throw<CustomException>(() => resolver.ResolveForCurrentRequest());
        rejection.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public void ResolveDefault_Should_Throw_When_DefaultOriginHasNoScheme()
    {
        var resolver = CreateResolver([], "app.example.com");

        var error = Should.Throw<CustomException>(() => resolver.ResolveDefault());
        error.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
    }

    [Fact]
    public void ResolveDefault_Should_KeepBasePath_When_TheDefaultCarriesOne()
    {
        var resolver = CreateResolver([], "https://example.com/app/");

        resolver.ResolveDefault().ShouldBe("https://example.com/app");
    }

    private FrontendOriginResolver CreateResolver(string[] allowedOrigins, string? defaultOrigin = null)
    {
        var policy = new FrontendOptions
        {
            AllowedOrigins = [.. allowedOrigins],
            DefaultOrigin = defaultOrigin
        };

        return new FrontendOriginResolver(
            requests,
            Options.Create(policy),
            NullLogger<FrontendOriginResolver>.Instance);
    }

    private void SetOriginHeader(string? origin)
    {
        var context = new DefaultHttpContext();
        if (origin is not null)
        {
            context.Request.Headers.Origin = origin;
        }

        requests.HttpContext.Returns(context);
    }

    private void SetRequestHost(string scheme, string host)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString(host);
        requests.HttpContext.Returns(context);
    }
}
