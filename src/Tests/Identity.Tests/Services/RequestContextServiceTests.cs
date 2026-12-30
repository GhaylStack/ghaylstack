using System.Net;
using GhaylStack.Framework.Web.Origin;
using GhaylStack.Modules.Identity.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Identity.Tests.Services;

public sealed class RequestContextServiceTests
{
    private const string ClientIdHeader = "X-Client-Id";
    private readonly IHttpContextAccessor _requests = Substitute.For<IHttpContextAccessor>();

    [Fact]
    public void IpAddress_Should_ReturnRemoteIp_When_ConnectionHasAddress()
    {
        var incoming = new DefaultHttpContext();
        incoming.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.5");
        SetHttpContext(incoming);

        CreateService().IpAddress.ShouldBe("203.0.113.5");
    }

    [Fact]
    public void IpAddress_Should_ReturnNull_When_NoHttpContext()
    {
        SetHttpContext(null);

        CreateService().IpAddress.ShouldBeNull();
    }

    [Fact]
    public void UserAgent_Should_ReturnHeaderValue_When_Present()
    {
        var incoming = new DefaultHttpContext();
        incoming.Request.Headers.UserAgent = "Mozilla/5.0 TestAgent";
        SetHttpContext(incoming);

        CreateService().UserAgent.ShouldBe("Mozilla/5.0 TestAgent");
    }

    [Fact]
    public void UserAgent_Should_ReturnEmptyString_When_HeaderMissing()
    {
        SetHttpContext(new DefaultHttpContext());

        CreateService().UserAgent.ShouldBe(string.Empty);
    }

    [Fact]
    public void UserAgent_Should_ReturnNull_When_NoHttpContext()
    {
        SetHttpContext(null);

        CreateService().UserAgent.ShouldBeNull();
    }

    [Fact]
    public void ClientId_Should_ReturnHeaderValue_When_XClientIdPresent()
    {
        var incoming = new DefaultHttpContext();
        incoming.Request.Headers[ClientIdHeader] = "mobile-app";
        SetHttpContext(incoming);

        CreateService().ClientId.ShouldBe("mobile-app");
    }

    [Fact]
    public void ClientId_Should_ReturnWebDefault_When_HeaderMissing()
    {
        SetHttpContext(new DefaultHttpContext());

        CreateService().ClientId.ShouldBe("web");
    }

    [Fact]
    public void ClientId_Should_ReturnWebDefault_When_HeaderWhitespace()
    {
        var incoming = new DefaultHttpContext();
        incoming.Request.Headers[ClientIdHeader] = "   ";
        SetHttpContext(incoming);

        CreateService().ClientId.ShouldBe("web");
    }

    [Fact]
    public void ClientId_Should_ReturnWebDefault_When_NoHttpContext()
    {
        SetHttpContext(null);

        CreateService().ClientId.ShouldBe("web");
    }

    [Fact]
    public void Origin_Should_ReturnConfiguredOrigin_When_OriginUrlConfigured()
    {
        var service = CreateService(new Uri("https://configured.example.com/"));
        SetRequest("http", "request.example.com");

        service.Origin.ShouldBe("https://configured.example.com");
    }

    [Fact]
    public void Origin_Should_DeriveFromRequest_When_NoOriginConfigured()
    {
        var service = CreateService();
        SetRequest("https", "app.example.com");

        service.Origin.ShouldBe("https://app.example.com");
    }

    [Fact]
    public void Origin_Should_IncludePathBase_When_RequestHasPathBase()
    {
        var service = CreateService();
        SetRequest("https", "app.example.com", "/api");

        service.Origin.ShouldBe("https://app.example.com/api");
    }

    [Fact]
    public void Origin_Should_ReturnNull_When_NoOriginConfiguredAndNoHttpContext()
    {
        var service = CreateService();
        SetHttpContext(null);

        service.Origin.ShouldBeNull();
    }

    [Fact]
    public void Origin_Should_ReturnNull_When_RequestHasNoHost()
    {
        var service = CreateService();
        SetRequest("https");

        service.Origin.ShouldBeNull();
    }

    private RequestContextService CreateService(Uri? originUrl = null)
    {
        var options = Options.Create(new OriginOptions { OriginUrl = originUrl });
        return new RequestContextService(_requests, options);
    }

    private void SetHttpContext(HttpContext? context) => _requests.HttpContext.Returns(context);

    private void SetRequest(string scheme, string? host = null, string? pathBase = null)
    {
        var incoming = new DefaultHttpContext();
        var request = incoming.Request;
        request.Scheme = scheme;
        if (host is not null)
        {
            request.Host = new HostString(host);
        }

        if (pathBase is not null)
        {
            request.PathBase = new PathString(pathBase);
        }

        SetHttpContext(incoming);
    }
}
