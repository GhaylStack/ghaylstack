using Microsoft.Extensions.Configuration;
using Shouldly;
using Xunit;

namespace Framework.Tests.Web;

public sealed class ShippedConfigurationTests
{
    private const string FrontendOrigins = "FrontendOptions:AllowedOrigins";
    private const string DefaultOrigin = "FrontendOptions:DefaultOrigin";

    [Fact]
    public void Production_Should_TrustNoLocalhostOrigin_When_TheShippedFilesAreLoadedInOrder()
    {
        var production = LoadFor("Production");

        OriginsOf(production, FrontendOrigins).ShouldBeEmpty();
        OriginsOf(production, "CorsOptions:AllowedOrigins").ShouldBeEmpty();
        production[DefaultOrigin].ShouldBeNullOrEmpty();
    }

    [Fact]
    public void Development_Should_TrustTheTwoLocalSpas_When_TheShippedFilesAreLoadedInOrder()
    {
        var development = LoadFor("Development");
        string[] localOrigins = ["http://localhost:5173", "http://localhost:5174"];

        OriginsOf(development, FrontendOrigins).ShouldBe(localOrigins);
        development[DefaultOrigin].ShouldBe("http://localhost:5174");
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void Environments_Should_ShipAnEmptyRedisKeyPrefix(string environment)
    {
        var settings = LoadFor(environment);

        settings["CachingOptions:KeyPrefix"].ShouldBeNullOrEmpty();
    }

    private static string[] OriginsOf(IConfiguration configuration, string section) =>
        configuration.GetSection(section).Get<string[]>() ?? [];

    private static IConfigurationRoot LoadFor(string environment) =>
        ReadSettings(HostDirectory(), environment);

    private static string HostDirectory() => FindApiFolder(AppContext.BaseDirectory);

    internal static string FindApiFolder(string start)
    {
        for (DirectoryInfo? folder = new(start); folder is not null; folder = folder.Parent)
        {
            var api = Path.Combine(folder.FullName, "src", "Host", "GhaylStack.Api");
            if (File.Exists(Path.Combine(api, "appsettings.json")))
            {
                return api;
            }
        }

        throw new InvalidOperationException(
            "Could not locate src/Host/GhaylStack.Api from the test output directory.");
    }

    // Both suites need the binder's indexed overlay of the shipped arrays.
    internal static IConfigurationRoot ReadSettings(string directory, string environment) =>
        new ConfigurationBuilder()
            .SetBasePath(directory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile($"appsettings.{environment}.json", optional: false)
            .Build();
}
