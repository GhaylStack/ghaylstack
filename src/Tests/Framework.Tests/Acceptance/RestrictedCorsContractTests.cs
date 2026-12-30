using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using GhaylStack.Framework.Web.Cors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Framework.Tests.Acceptance;

public sealed class RestrictedCorsContractTests
{
    private const string Origin = "https://browser.example.test";
    private const string OtherOrigin = "https://other.example.test";
    private const string BaseFile = "appsettings.json";
    private const string ProductionFile = "appsettings.Production.json";
    private static readonly StringComparer HeaderComparer = StringComparer.OrdinalIgnoreCase;
    private static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE"];

    [Theory]
    [InlineData(BaseFile, null)]
    [InlineData(ProductionFile, null)]
    [InlineData(BaseFile, ProductionFile)]
    public async Task Each_shipped_configuration_and_the_deployment_overlay_restrict_browser_access(
        string first, string? overlay)
    {
        var settings = ReadRestrictedSettings(first, overlay);
        Assert.False(settings.AllowAll);
        Assert.Equal(Methods, settings.AllowedMethods);
        var headers = settings.AllowedHeaders;
        Assert.Equal(9, headers.Length);

        // The canonical entry is last. Only one other distinct app hint may be selected.
        var canonical = headers[^1];
        Assert.True(IsHint(canonical));
        var secondary = Assert.Single(headers.Where(name => IsHint(name) && !HeaderComparer.Equals(name, canonical))
            .Distinct(HeaderComparer));
        string[] expected =
        [
            "content-type", "authorization", "tenant", secondary, "idempotency-key",
            "x-requested-with", "x-signalr-user-agent", "if-match", canonical
        ];
        Assert.Equal(expected, headers);
        await VerifyBrowserAsync(settings, canonical, secondary);
    }

    [Fact]
    public void Deployment_keeps_the_same_ordered_headers_as_the_base_file()
    {
        var baseline = ReadRestrictedSettings(BaseFile, null);
        var production = ReadRestrictedSettings(ProductionFile, null);
        Assert.Equal(baseline.AllowedHeaders, production.AllowedHeaders);
    }

    [Fact]
    public async Task Explicit_restrictions_replace_all_wildcard_defaults()
    {
        var defaults = new CorsOptions();
        Assert.True(defaults.AllowAll);
        Assert.Empty(defaults.AllowedOrigins);
        Assert.Equal("*", Assert.Single(defaults.AllowedMethods));
        Assert.Equal("*", Assert.Single(defaults.AllowedHeaders));

        const string first = "X-Client-App";
        const string second = "X-Portal-App";
        await VerifyBrowserAsync(new CorsOptions
        {
            AllowAll = false,
            AllowedOrigins = [Origin],
            AllowedMethods = ["POST"],
            AllowedHeaders = ["tenant", first, second]
        }, first, second);
    }

    [Theory]
    [InlineData("AllowedOrigins")]
    [InlineData("AllowedMethods")]
    [InlineData("AllowedHeaders")]
    public async Task Missing_restricted_collection_fails_resolution_and_startup(string missing)
    {
        var settings = new CorsOptions
        {
            AllowAll = false,
            AllowedOrigins = missing == "AllowedOrigins" ? [] : [Origin],
            AllowedMethods = missing == "AllowedMethods" ? [] : ["POST"],
            AllowedHeaders = missing == "AllowedHeaders" ? [] : ["tenant"]
        };
        using var provider = new ServiceCollection().AddLogging()
            .AddGhaylCors(Configuration(settings)).BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<CorsOptions>>();
        Assert.Throws<OptionsValidationException>(() => options.Value);
        var startup = provider.GetRequiredService<IAsyncStartupValidator>();
        await Assert.ThrowsAsync<OptionsValidationException>(async () =>
            await startup.ValidateAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
    }

    private static bool IsHint(string name) =>
        name.Length is >= 7 and <= 128
        && name.StartsWith("X-", StringComparison.OrdinalIgnoreCase)
        && name.EndsWith("-App", StringComparison.OrdinalIgnoreCase)
        && !name.Contains("--", StringComparison.Ordinal)
        && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');

    private static CorsOptions ReadRestrictedSettings(string first, string? overlay)
    {
        var builder = new ConfigurationBuilder();
        using var primary = ReadSection(first);
        builder.AddJsonStream(primary);
        using var additional = overlay is null ? null : ReadSection(overlay);
        if (additional is not null)
        {
            builder.AddJsonStream(additional);
        }

        var section = builder.Build().GetRequiredSection(nameof(CorsOptions));
        return new CorsOptions
        {
            AllowAll = section.GetRequiredSection(nameof(CorsOptions.AllowAll)).Get<bool>(),
            AllowedMethods = section.GetRequiredSection(nameof(CorsOptions.AllowedMethods)).Get<string[]>() ?? [],
            AllowedHeaders = section.GetRequiredSection(nameof(CorsOptions.AllowedHeaders)).Get<string[]>() ?? [],
            // Supply exactly one synthetic browser origin, regardless of the deployment's origins.
            AllowedOrigins = [Origin]
        };
    }

    private static MemoryStream ReadSection(string file)
    {
        using var input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "HostConfiguration", file));
        using var json = JsonDocument.Parse(input, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        });
        var section = json.RootElement.GetProperty(nameof(CorsOptions));
        return new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new { CorsOptions = section }));
    }

    private static IConfiguration Configuration(CorsOptions options)
    {
        using var input = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new { CorsOptions = options }));
        return new ConfigurationBuilder().AddJsonStream(input).Build();
    }

    private static async Task VerifyBrowserAsync(CorsOptions settings, string canonical, string secondary)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        var server = Substitute.For<IServer>();
        server.Features.Returns(new FeatureCollection());
        builder.Services.AddSingleton(server);
        builder.Services.AddLogging();
        builder.Services.AddGhaylCors(Configuration(settings));
        using var app = builder.Build();
        await app.Services.GetRequiredService<IAsyncStartupValidator>()
            .ValidateAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        app.UseGhaylCors();
        app.Run(context =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.Headers.ETag = "\"revision-7\"";
            return Task.CompletedTask;
        });
        var pipeline = ((IApplicationBuilder)app).Build();
        var requested = $"{canonical.ToUpperInvariant()}, {secondary.ToUpperInvariant()}";
        var preflight = await SendAsync(pipeline, app.Services, Origin, requested).ConfigureAwait(true);
        Assert.Equal(StatusCodes.Status204NoContent, preflight.StatusCode);
        Assert.Equal(Origin, preflight.Headers.AccessControlAllowOrigin.ToString());
        Assert.Equal("true", preflight.Headers.AccessControlAllowCredentials.ToString());
        var methods = preflight.Headers.GetCommaSeparatedValues("Access-Control-Allow-Methods");
        var granted = preflight.Headers.GetCommaSeparatedValues("Access-Control-Allow-Headers");
        Assert.Contains(HttpMethods.Post, methods);
        Assert.Contains(canonical, granted, HeaderComparer);
        Assert.Contains(secondary, granted, HeaderComparer);
        Assert.Equal(settings.AllowedMethods.Order(StringComparer.Ordinal), methods.Order(StringComparer.Ordinal));
        Assert.Equal(settings.AllowedHeaders.Order(HeaderComparer), granted.Order(HeaderComparer), HeaderComparer);

        var untrusted = await SendAsync(pipeline, app.Services, OtherOrigin, requested).ConfigureAwait(true);
        Assert.False(untrusted.Headers.ContainsKey("Access-Control-Allow-Origin"));

        var otherPost = await SendAsync(pipeline, app.Services, OtherOrigin, null).ConfigureAwait(true);
        Assert.False(otherPost.Headers.ContainsKey("Access-Control-Allow-Origin"));
        Assert.False(otherPost.Headers.ContainsKey("Access-Control-Allow-Credentials"));

        const string unlisted = "X-Unlisted-App";
        var unlistedResponse = await SendAsync(pipeline, app.Services, Origin, unlisted).ConfigureAwait(true);
        var returned = unlistedResponse.Headers.GetCommaSeparatedValues("Access-Control-Allow-Headers");
        Assert.DoesNotContain(unlisted, returned, HeaderComparer);
        Assert.DoesNotContain("*", returned);

        var ordinary = await SendAsync(pipeline, app.Services, Origin, null).ConfigureAwait(true);
        Assert.Equal(StatusCodes.Status200OK, ordinary.StatusCode);
        Assert.Equal(Origin, ordinary.Headers.AccessControlAllowOrigin.ToString());
        Assert.Equal("true", ordinary.Headers.AccessControlAllowCredentials.ToString());
        Assert.Equal("\"revision-7\"", ordinary.Headers.ETag.ToString());
        Assert.Contains("ETag", ordinary.Headers.GetCommaSeparatedValues("Access-Control-Expose-Headers"),
            HeaderComparer);
    }

    private static async Task<HttpResponse> SendAsync(RequestDelegate pipeline, IServiceProvider services,
        string origin, string? requestedHeaders)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        var response = new StartingResponse();
        context.Features.Set<IHttpResponseFeature>(response);
        context.Request.Method = requestedHeaders is null ? HttpMethods.Post : HttpMethods.Options;
        context.Request.Headers.Origin = origin;
        if (requestedHeaders is not null)
        {
            context.Request.Headers.AccessControlRequestMethod = HttpMethods.Post;
            context.Request.Headers.AccessControlRequestHeaders = requestedHeaders;
        }

        await pipeline(context).ConfigureAwait(true);
        await response.StartAsync().ConfigureAwait(true);
        return context.Response;
    }

    // The transport normally invokes OnStarting after the application returns.
    // The ordinary CORS response is written by the middleware's registered callback.
    private sealed class StartingResponse : HttpResponseFeature
    {
        private readonly Stack<Func<Task>> _callbacks = new();

        public override void OnStarting(Func<object, Task> callback, object state) =>
            _callbacks.Push(() => callback(state));

        public async Task StartAsync()
        {
            while (_callbacks.TryPop(out var callback))
            {
                await callback().ConfigureAwait(true);
            }
        }
    }
}
