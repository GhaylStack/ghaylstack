using GhaylStack.Framework.Web.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

namespace Framework.Tests.Web;

public sealed class SecurityHeadersMiddlewareTests
{
    private const string Policy = "Content-Security-Policy";
    private const string Transport = "Strict-Transport-Security";
    private const string ContentType = "X-Content-Type-Options";
    private const string Downstream = "__nextInvoked";

    [Fact]
    public async Task InvokeAsync_Should_SetBaseHeaders_When_Enabled()
    {
        var exchange = await InvokeAsync(new());
        var headers = exchange.Response.Headers;

        headers[ContentType].ToString().ShouldBe("nosniff");
        headers["X-Frame-Options"].ToString().ShouldBe("DENY");
        headers["Referrer-Policy"].ToString().ShouldBe("strict-origin-when-cross-origin");
        headers["X-XSS-Protection"].ToString().ShouldBe("0");
        headers[Policy].ToString().ShouldContain("default-src 'self'");
        (exchange.Items[Downstream] is true).ShouldBeTrue();
    }

    [Fact]
    public async Task InvokeAsync_Should_AddHsts_When_RequestIsHttps()
    {
        var exchange = await InvokeAsync(new(), https: true);

        exchange.Response.Headers[Transport].ToString().ShouldBe("max-age=31536000; includeSubDomains");
    }

    [Fact]
    public async Task InvokeAsync_Should_OmitHsts_When_RequestIsHttp()
    {
        var exchange = await InvokeAsync(new(), https: false);

        exchange.Response.Headers.ContainsKey(Transport).ShouldBeFalse();
    }

    [Fact]
    public async Task InvokeAsync_Should_IncludeUnsafeInlineStyles_When_AllowInlineStylesTrue()
    {
        var exchange = await InvokeAsync(new() { AllowInlineStyles = true });

        exchange.Response.Headers[Policy].ToString().ShouldContain("'unsafe-inline'");
    }

    [Fact]
    public async Task InvokeAsync_Should_OmitUnsafeInlineStyles_When_AllowInlineStylesFalse()
    {
        var exchange = await InvokeAsync(new() { AllowInlineStyles = false });
        var directives = exchange.Response.Headers[Policy].ToString();

        directives.ShouldContain("style-src 'self'");
        directives.ShouldNotContain("'unsafe-inline'");
    }

    [Fact]
    public async Task InvokeAsync_Should_AppendCustomSources_When_Provided()
    {
        var exchange = await InvokeAsync(new()
        {
            ScriptSources = ["https://cdn.example.com"],
            StyleSources = ["https://styles.example.com"]
        });
        var directives = exchange.Response.Headers[Policy].ToString();

        directives.ShouldContain("https://cdn.example.com");
        directives.ShouldContain("https://styles.example.com");
    }

    [Fact]
    public async Task InvokeAsync_Should_SkipHeaders_When_Disabled()
    {
        var exchange = await InvokeAsync(new() { Enabled = false });
        var headers = exchange.Response.Headers;

        headers.ContainsKey(ContentType).ShouldBeFalse();
        headers.ContainsKey(Policy).ShouldBeFalse();
        (exchange.Items[Downstream] is true).ShouldBeTrue();
    }

    [Fact]
    public async Task InvokeAsync_Should_SkipHeaders_When_PathExcluded()
    {
        var exchange = await InvokeAsync(new(), path: "/scalar/index.html");

        exchange.Response.Headers.ContainsKey(ContentType).ShouldBeFalse();
        (exchange.Items[Downstream] is true).ShouldBeTrue();
    }

    [Fact]
    public async Task InvokeAsync_Should_NotOverwriteCsp_When_AlreadyPresent()
    {
        var exchange = new DefaultHttpContext();
        exchange.Request.Path = "/api";
        exchange.Response.Headers[Policy] = "default-src 'none'";
        var middleware = new SecurityHeadersMiddleware(
            static _ => Task.CompletedTask,
            Options.Create(new SecurityHeadersOptions()));

        await middleware.InvokeAsync(exchange);

        exchange.Response.Headers[Policy].ToString().ShouldBe("default-src 'none'");
    }

    private static async Task<HttpContext> InvokeAsync(
        SecurityHeadersOptions options,
        string path = "/api/v1/users",
        bool https = false)
    {
        var exchange = new DefaultHttpContext();
        exchange.Request.Path = path;
        if (https)
        {
            exchange.Request.Scheme = "https";
        }

        var called = false;
        Task RecordCall(HttpContext _)
        {
            called = true;
            return Task.CompletedTask;
        }

        var middleware = new SecurityHeadersMiddleware(RecordCall, Options.Create(options));
        await middleware.InvokeAsync(exchange);
        exchange.Items[Downstream] = called;
        return exchange;
    }
}
