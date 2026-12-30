using Microsoft.Extensions.Configuration;
using Shouldly;
using Xunit;

namespace Framework.Tests.Web;

public sealed class CorsHeaderConfigurationTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void AllowedHeaders_Should_CarryIfMatch_When_TheShippedFilesAreLoadedInOrder(string environment)
    {
        var effective = ShippedConfigurationTests.ReadSettings(HostDirectory(), environment);
        var names = effective.GetSection("CorsOptions:AllowedHeaders").Get<string[]>() ?? [];

        names.ShouldContain("if-match");
    }

    private static string HostDirectory() =>
        ShippedConfigurationTests.FindApiFolder(AppContext.BaseDirectory);
}
