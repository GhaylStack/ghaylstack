using GhaylStack.Framework.Web;
using GhaylStack.Framework.Web.Frontend;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Framework.Tests.Web;

public sealed class PlatformTransportTests
{
    private const string AllowedOrigin = "https://ui.example";

    [Theory]
    [InlineData(false, true, true, false)]
    [InlineData(true, null, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, true)]
    [InlineData(true, null, true, true)]
    [InlineData(true, false, true, true)]
    public void CorsRequiresAnExplicitPolicyAndAnEnabledHost(bool enabled, bool? allowAll, bool hasOrigin, bool expected)
    {
        using var configuration = new ConfigurationManager();
        if (allowAll.HasValue)
        {
            configuration["CorsOptions:AllowAll"] = allowAll.Value ? "true" : "false";
        }

        if (hasOrigin)
        {
            configuration["CorsOptions:AllowedOrigins:0"] = AllowedOrigin;
        }

        Assert.Equal(expected, PlatformHttp.CorsEnabled(configuration, enabled));
    }

    [Theory]
    [InlineData(null, "false")]
    [InlineData("false", "false")]
    [InlineData("true", "true")]
    public void ExplicitOriginsDoNotImplyAllowAll(string? configured, string effective)
    {
        using var configuration = new ConfigurationManager();
        configuration["CorsOptions:AllowedOrigins:0"] = AllowedOrigin;
        if (configured is not null)
        {
            configuration["CorsOptions:AllowAll"] = configured;
        }

        var policy = PlatformHttp.CorsConfiguration(configuration);
        Assert.Equal(effective, policy["CorsOptions:AllowAll"]);
        Assert.Equal(AllowedOrigin, policy["CorsOptions:AllowedOrigins:0"]);
        Assert.Equal(configured, configuration["CorsOptions:AllowAll"]);
    }

    [Theory]
    [InlineData(false, "true", false)]
    [InlineData(true, null, true)]
    [InlineData(true, "false", false)]
    [InlineData(true, "true", true)]
    public void DocumentationHonorsBothSwitches(bool enabled, string? configured, bool expected)
    {
        using var configuration = new ConfigurationManager();
        if (configured is not null)
        {
            configuration["OpenApiOptions:Enabled"] = configured;
        }

        Assert.Equal(expected, PlatformHttp.DocumentsEnabled(configuration, enabled));
    }

    [Theory]
    [InlineData("OPTIONS", AllowedOrigin, StatusCodes.Status204NoContent, AllowedOrigin)]
    [InlineData("OPTIONS", "https://other.example", StatusCodes.Status204NoContent, null)]
    [InlineData("GET", AllowedOrigin, StatusCodes.Status307TemporaryRedirect, null)]
    public async Task CorsPreflightRunsBeforeTheHttpsRedirect(
        string method, string origin, int expectedStatus, string? expectedOrigin)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["CorsOptions:AllowAll"] = "false";
        builder.Configuration["CorsOptions:AllowedOrigins:0"] = AllowedOrigin;
        builder.Configuration["CorsOptions:AllowedHeaders:0"] = "Content-Type";
        builder.Configuration["CorsOptions:AllowedHeaders:1"] = "Authorization";
        builder.Configuration["CorsOptions:AllowedMethods:0"] = "GET";
        builder.Configuration["CorsOptions:AllowedMethods:1"] = "POST";
        builder.Configuration["FrontendOptions:AllowedOrigins:0"] = AllowedOrigin;
        builder.Configuration["FrontendOptions:DefaultOrigin"] = AllowedOrigin;
        builder.Services.AddHttpsRedirection(static settings => settings.HttpsPort = 443);
        builder.AddGhaylPlatform(static options =>
        {
            options.EnableOpenTelemetry = false;
            options.EnableOpenApi = false;
            options.EnableIdempotency = false;
        });

        await using var app = builder.Build();
        PlatformHttp.ConfigureTransport(app, new GhaylPipelineOptions { ServeStaticFiles = false });
        var pipeline = ((IApplicationBuilder)app).Build();

        await using var scope = app.Services.CreateAsyncScope();
        var request = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        request.Request.Method = method;
        request.Request.Scheme = "http";
        request.Request.Host = new HostString("api.example");
        request.Request.Headers.Origin = origin;
        if (method == "OPTIONS")
        {
            request.Request.Headers.AccessControlRequestMethod = "GET";
            request.Request.Headers.AccessControlRequestHeaders = "Authorization";
        }

        await pipeline(request);
        Assert.Equal(expectedStatus, request.Response.StatusCode);
        if (method == "OPTIONS")
        {
            Assert.Equal(expectedOrigin, request.Response.Headers.AccessControlAllowOrigin.SingleOrDefault());
            Assert.False(request.Response.Headers.ContainsKey("Location"));
        }
        else
        {
            Assert.Equal("https://api.example/", request.Response.Headers.Location.ToString());
        }
    }

    [Fact]
    public void MissingOriginsProduceIndependentDiagnostics()
    {
        var log = new OriginLog();
        PlatformHttp.ReportOrigins(log, new FrontendOptions());
        Assert.Collection(log.Entries,
            warning =>
            {
                Assert.Equal(LogLevel.Warning, warning.Level);
                Assert.Contains("FrontendOptions:AllowedOrigins", warning.Message, StringComparison.Ordinal);
                Assert.Contains("0 usable", warning.Message, StringComparison.Ordinal);
            },
            error =>
            {
                Assert.Equal(LogLevel.Error, error.Level);
                Assert.Contains("FrontendOptions:DefaultOrigin", error.Message, StringComparison.Ordinal);
            });
    }

    [Fact]
    public void OriginDiagnosticsIncludeCountsAndExcludeConfiguredValues()
    {
        var log = new OriginLog();
        PlatformHttp.ReportOrigins(log, new FrontendOptions
        {
            DefaultOrigin = "invalid-default",
            AllowedOrigins = [AllowedOrigin + "///", "invalid-origin", "", "https://second.example/"]
        });

        var warning = Assert.Single(log.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("2 usable entries out of 4", warning.Message, StringComparison.Ordinal);
        Assert.Single(log.Entries, entry => entry.Level == LogLevel.Error);
        Assert.All(log.Entries, entry =>
        {
            Assert.DoesNotContain("example", entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("invalid-", entry.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void AbsoluteOriginsProduceNoWarnings()
    {
        var log = new OriginLog();
        PlatformHttp.ReportOrigins(log, new FrontendOptions
        {
            DefaultOrigin = AllowedOrigin,
            AllowedOrigins = [AllowedOrigin + "///"]
        });

        Assert.Empty(log.Entries);
    }

    private sealed class OriginLog : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }
}
