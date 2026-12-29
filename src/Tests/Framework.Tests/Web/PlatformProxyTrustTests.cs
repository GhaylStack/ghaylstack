using GhaylStack.Framework.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Net;
using Xunit;

namespace Framework.Tests.Web;

public sealed class PlatformProxyTrustTests
{
    private const ForwardedHeaders Permitted = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    private const string Proxies = "TrustedProxyOptions:KnownProxies";
    private const string Networks = "TrustedProxyOptions:KnownNetworks";
    private const string HopLimit = "TrustedProxyOptions:ForwardLimit";

    [Fact]
    public async Task AutomaticForwardingRestoresLoopbackAfterHostDefaults()
    {
        var builder = WebApplication.CreateBuilder(["--FORWARDEDHEADERS_ENABLED=true"]);
        builder.AddGhaylPlatform(DisableOptionalServices);
        await using var app = builder.Build();
        AssertLoopback(app.Services);
    }

    [Fact]
    public void LateHostConfigurationCannotBroadenTrust()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.AddGhaylPlatform(DisableOptionalServices);
        builder.Services.Configure<ForwardedHeadersOptions>(static options =>
        {
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            options.ForwardLimit = null;
            options.ForwardedHeaders = ForwardedHeaders.All;
        });

        using var host = builder.Build();
        AssertLoopback(host.Services);
    }

    [Theory]
    [InlineData("192.0.2.5", "198.51.100.10", "https")]
    [InlineData("192.0.2.6", "192.0.2.6", "http")]
    public async Task ForwardingChecksPeerAndIgnoresHost(string peer, string expectedAddress, string expectedScheme)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration[Proxies + ":0"] = "192.0.2.5";
        ProxyTrust.Register(builder.Services, builder.Configuration);
        await using var app = builder.Build();
        app.UseForwardedHeaders();
        app.Run(static _ => Task.CompletedTask);
        var pipeline = ((IApplicationBuilder)app).Build();

        var context = new DefaultHttpContext { RequestServices = app.Services };
        context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        context.Request.Host = new HostString("api.example");
        context.Request.Scheme = "http";
        context.Request.Headers["X-Forwarded-For"] = "198.51.100.11, 198.51.100.10";
        context.Request.Headers["X-Forwarded-Proto"] = "http, https";
        context.Request.Headers["X-Forwarded-Host"] = "other.example";

        await pipeline(context);
        Assert.Equal(IPAddress.Parse(expectedAddress), context.Connection.RemoteIpAddress);
        Assert.Equal(expectedScheme, context.Request.Scheme);
        Assert.Equal("api.example", context.Request.Host.Value);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ExplicitTrustRemovesDefaultsFromBothLists(bool includeProxies, bool includeNetworks)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration[HopLimit] = "3";
        if (includeProxies)
        {
            builder.Configuration[Proxies + ":0"] = "192.0.2.5";
            builder.Configuration[Proxies + ":1"] = "2001:db8::1";
        }

        if (includeNetworks)
        {
            builder.Configuration[Networks + ":0"] = "198.51.100.0/24";
            builder.Configuration[Networks + ":1"] = "2001:db8:1::/48";
        }

        builder.AddGhaylPlatform(DisableOptionalServices);
        using var host = builder.Build();
        var options = Resolve(host.Services);
        Assert.Equal(Permitted, options.ForwardedHeaders);
        Assert.Equal(3, options.ForwardLimit);
        IPAddress[] expectedProxies = includeProxies
            ? [IPAddress.Parse("192.0.2.5"), IPAddress.Parse("2001:db8::1")]
            : [];
        System.Net.IPNetwork[] expectedNetworks = includeNetworks
            ? [System.Net.IPNetwork.Parse("198.51.100.0/24"), System.Net.IPNetwork.Parse("2001:db8:1::/48")]
            : [];
        Assert.Equal(expectedProxies, options.KnownProxies);
        Assert.Equal(expectedNetworks, options.KnownIPNetworks);
    }

    [Theory]
    [InlineData(Proxies, "192.0.2.999")]
    [InlineData(Proxies, "2001:db8:::1")]
    [InlineData(Proxies, "127.1")]
    [InlineData(Networks, "192.0.2.0/34")]
    [InlineData(Networks, "2001:db8::/129")]
    [InlineData(Networks, "198.51.100.4")]
    [InlineData(Networks, "192.0.2.0/not-a-prefix")]
    [InlineData(HopLimit, "0")]
    [InlineData(HopLimit, "-1")]
    public void InvalidTrustSettingsFailAtResolution(string key, string value)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration[key == HopLimit ? key : key + ":0"] = value;
        builder.AddGhaylPlatform(DisableOptionalServices);
        using var host = builder.Build();

        var error = Assert.Throws<InvalidOperationException>(() => Resolve(host.Services));
        Assert.Contains(key, error.Message, StringComparison.Ordinal);
        Assert.Contains(key == HopLimit ? "is " + value : value, error.Message, StringComparison.Ordinal);
    }

    private static void AssertLoopback(IServiceProvider services)
    {
        var actual = Resolve(services);
        var defaults = new ForwardedHeadersOptions();
        Assert.Equal(Permitted, actual.ForwardedHeaders);
        Assert.Equal(1, actual.ForwardLimit);
        Assert.Equal(defaults.KnownProxies, actual.KnownProxies);
        Assert.Equal(defaults.KnownIPNetworks, actual.KnownIPNetworks);
    }

    private static ForwardedHeadersOptions Resolve(IServiceProvider services) =>
        services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;

    private static void DisableOptionalServices(GhaylPlatformOptions options)
    {
        options.EnableOpenTelemetry = false;
        options.EnableOpenApi = false;
        options.EnableIdempotency = false;
        options.EnableCors = false;
    }
}
