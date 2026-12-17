using GhaylStack.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;

namespace Framework.Tests.Web;

public sealed class DevelopmentSettingsTests
{
    [Fact]
    public void Invalid_Local_File_Fails_Without_Reporting_Json_Values()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "appsettings.Development.local.json"),
                """{"synthetic-private-value":}""");
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ContentRootPath = directory.FullName,
                EnvironmentName = "Development"
            });
            using var configuration = (IDisposable)builder.Configuration;

            var error = Should.Throw<InvalidOperationException>(() => DevelopmentSettings.AddLocalOverride(builder));
            error.Message.ShouldContain("appsettings.Development.local.json");
            error.ToString().ShouldNotContain("synthetic-private-value");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("Development", false, false, false, "tracked")]
    [InlineData("Development", true, false, false, "local")]
    [InlineData("Development", true, true, false, "environment")]
    [InlineData("Development", true, true, true, "command")]
    [InlineData("Production", true, false, false, "tracked")]
    [InlineData("Staging", true, false, false, "tracked")]
    public void Local_File_Only_Overrides_Development_Defaults(
        string environment, bool local, bool variable, bool command, string expected)
    {
        var directory = Directory.CreateTempSubdirectory();
        string prefix = $"TEST_{Guid.NewGuid():N}_";
        string key = prefix + "Probe__Value";
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, $"appsettings.{environment}.json"),
                """{"Probe":{"Value":"tracked","Sibling":"preserved"}}""");
            if (local)
            {
                File.WriteAllText(Path.Combine(directory.FullName, "appsettings.Development.local.json"),
                    """{"Probe":{"Value":"local"}}""");
            }

            Environment.SetEnvironmentVariable(key, variable ? "environment" : null);
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ContentRootPath = directory.FullName,
                EnvironmentName = environment
            });
            using var configuration = (IDisposable)builder.Configuration;
            builder.Configuration.AddEnvironmentVariables(prefix);
            if (command)
            {
                builder.Configuration.AddCommandLine(["--Probe:Value=command"]);
            }

            DevelopmentSettings.AddLocalOverride(builder);

            builder.Configuration["Probe:Value"].ShouldBe(expected);
            builder.Configuration["Probe:Sibling"].ShouldBe("preserved");
        }
        finally
        {
            Environment.SetEnvironmentVariable(key, null);
            directory.Delete(recursive: true);
        }
    }
}
