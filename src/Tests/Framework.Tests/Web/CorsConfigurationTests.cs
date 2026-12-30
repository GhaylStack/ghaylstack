using System.Text.Json;
using GhaylStack.Framework.Web.Cors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace Framework.Tests.Web;

public sealed class CorsConfigurationTests
{
    // appsettings files are read by the ASP.NET configuration loader, which accepts comments and
    // trailing commas, so parse them the same way.
    private static readonly JsonDocumentOptions AppSettingsJson = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Production.json")]
    public void AllowedMethods_Should_IncludePatch_When_RestrictedCorsIsConfigured(string fileName)
    {
        // Arrange
        string path = Path.Combine(AppContext.BaseDirectory, "HostConfiguration", fileName);

        // Act
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path), AppSettingsJson);
        JsonElement corsOptions = document.RootElement.GetProperty("CorsOptions");
        string[] allowedMethods = corsOptions
            .GetProperty("AllowedMethods")
            .EnumerateArray()
            .Select(method => method.GetString())
            .OfType<string>()
            .ToArray();

        // Assert
        corsOptions.GetProperty("AllowAll").GetBoolean().ShouldBeFalse();
        allowedMethods.ShouldContain("PATCH");
    }

    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Production.json")]
    public async Task LoginPreflight_AdvertisesOnlyCanonicalHintForConfiguredOrigins(string fileName)
    {
        const string origin = "https://portal.example";
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "HostConfiguration", fileName));
        builder.Configuration["CorsOptions:AllowedOrigins:0"] = origin;
        builder.Services.AddGhaylCors(builder.Configuration);
        await using var app = builder.Build();
        app.UseGhaylCors();
        var pipeline = ((IApplicationBuilder)app).Build();

        foreach (var requestOrigin in new[] { origin, "https://other.example" })
        {
            var context = new DefaultHttpContext { RequestServices = app.Services };
            context.Request.Method = HttpMethods.Options;
            context.Request.Headers.Origin = requestOrigin;
            context.Request.Headers.AccessControlRequestMethod = HttpMethods.Post;
            context.Request.Headers.AccessControlRequestHeaders = "content-type,tenant,x-ghayl-app";
            await pipeline(context);

            var headers = context.Response.Headers;
            if (requestOrigin != origin)
            {
                headers.AccessControlAllowOrigin.ToString().ShouldBeEmpty();
                continue;
            }

            context.Response.StatusCode.ShouldBe(StatusCodes.Status204NoContent);
            headers.AccessControlAllowOrigin.ToString().ShouldBe(origin);
            headers.AccessControlAllowCredentials.ToString().ShouldBe("true");
            headers.GetCommaSeparatedValues("Access-Control-Allow-Methods").ShouldContain("POST");
            var allowed = headers.GetCommaSeparatedValues("Access-Control-Allow-Headers");
            allowed.Where(IsHint).ToArray().ShouldBe(new[] { "x-ghayl-app" });
            allowed.ShouldNotContain("*");
            foreach (var required in context.Request.Headers.GetCommaSeparatedValues("Access-Control-Request-Headers"))
            {
                allowed.ShouldContain(h => string.Equals(h, required, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    private static bool IsHint(string name) =>
        name.StartsWith("x-", StringComparison.OrdinalIgnoreCase) &&
        name.EndsWith("-app", StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void ProductionOverlayIsRestrictedAndPreservesClientHeaderOrder()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "HostConfiguration");
        var settings = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(folder, "appsettings.json"))
            .AddJsonFile(Path.Combine(folder, "appsettings.Production.json"))
            .Build();
        string.Equals(settings["CorsOptions:AllowAll"], "false", StringComparison.OrdinalIgnoreCase).ShouldBeTrue();
        settings.GetSection("CorsOptions:AllowedHeaders").GetChildren().Select(item => item.Value).ToArray()
            .ShouldBe(new[] { "content-type", "authorization", "tenant", "idempotency-key", "x-requested-with",
                "x-signalr-user-agent", "if-match", "x-ghayl-app" });
        settings.GetSection("CorsOptions:AllowedMethods").GetChildren().Select(item => item.Value).ToArray()
            .ShouldBe(new[] { "GET", "POST", "PUT", "PATCH", "DELETE" });
    }

    [Theory]
    [InlineData("appsettings.json", "tenant")]
    [InlineData("appsettings.json", "x-ghayl-app")]
    [InlineData("appsettings.json", "x-fsh-app")]
    [InlineData("appsettings.json", "idempotency-key")]
    [InlineData("appsettings.json", "x-requested-with")]
    [InlineData("appsettings.json", "x-signalr-user-agent")]
    [InlineData("appsettings.Production.json", "tenant")]
    [InlineData("appsettings.Production.json", "x-ghayl-app")]
    [InlineData("appsettings.Production.json", "x-fsh-app")]
    [InlineData("appsettings.Production.json", "idempotency-key")]
    [InlineData("appsettings.Production.json", "x-requested-with")]
    [InlineData("appsettings.Production.json", "x-signalr-user-agent")]
    public void HeaderListKeepsRequiredTransportFieldsAndRejectsAlternateHints(string fileName, string header)
    {
        // Arrange
        string path = Path.Combine(AppContext.BaseDirectory, "HostConfiguration", fileName);

        // Act
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path), AppSettingsJson);
        string[] allowedHeaders = document.RootElement
            .GetProperty("CorsOptions")
            .GetProperty("AllowedHeaders")
            .EnumerateArray()
            .Select(h => h.GetString())
            .OfType<string>()
            .ToArray();

        // Assert
        bool expected = !IsHint(header) || header == "x-ghayl-app";
        allowedHeaders.Contains(header, StringComparer.OrdinalIgnoreCase).ShouldBe(expected);
        allowedHeaders.Where(IsHint).ToArray().ShouldBe(new[] { "x-ghayl-app" });
        allowedHeaders.ShouldNotContain("*");
    }
}
