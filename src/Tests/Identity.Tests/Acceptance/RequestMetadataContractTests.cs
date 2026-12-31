using GhaylStack.Framework.Web.Origin;
using GhaylStack.Modules.Identity.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Xunit;

namespace Identity.Tests.Acceptance;

public sealed class RequestMetadataContractTests
{
    [Theory]
    [InlineData("", "web")]
    [InlineData(" \t\u00A0", "web")]
    [InlineData("  kiosk ", "  kiosk ")]
    public void Client_metadata_preserves_nonblank_input_after_a_request_switch(string label, string expected)
    {
        var source = new RequestSource();
        var service = new RequestContextService(source, Options.Create(new OriginOptions()));
        var first = new DefaultHttpContext();
        first.Request.Headers["x-client-id"] = new[] { "desktop", "office" };
        first.Request.Headers.UserAgent = new[] { "Alpha", "Beta" };
        source.HttpContext = first;

        Assert.Equal("desktop,office", service.ClientId);
        Assert.Equal("Alpha,Beta", service.UserAgent);

        var second = new DefaultHttpContext();
        second.Request.Headers["X-Client-Id"] = label;
        source.HttpContext = second;
        Assert.Equal(expected, service.ClientId);
        Assert.Equal(string.Empty, service.UserAgent);
        Assert.Null(service.IpAddress);

        source.HttpContext = null;
        Assert.Null(service.UserAgent);
        Assert.Equal("web", service.ClientId);
    }

    [Fact]
    public void Request_fallback_keeps_the_framework_representation_of_host_and_path_only()
    {
        var current = new DefaultHttpContext();
        var request = current.Request;
        request.Scheme = "https";
        request.Host = new HostString("files.example", 8443);
        request.PathBase = new PathString("/app name///");
        request.Path = "/inbox";
        request.QueryString = new QueryString("?filter=mine");
        request.Headers["X-Forwarded-Host"] = "ignored.example";
        var source = new RequestSource { HttpContext = current };
        var service = new RequestContextService(source, Options.Create(new OriginOptions()));

        Assert.Equal("https://files.example:8443/app%20name", service.Origin);
        request.Host = new HostString("   ");
        Assert.Null(service.Origin);
        request.Host = new HostString("files.example");
        request.Scheme = " ";
        Assert.Null(service.Origin);
    }

    private sealed class RequestSource : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }
}
