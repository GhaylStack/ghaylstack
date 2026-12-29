using GhaylStack.Modules.Files.Services.Delivery;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Files.Tests;

public sealed class DownloadOriginTests
{
    [Theory]
    [InlineData("https://api.example.test", null, "https://api.example.test")]
    [InlineData("https://api.example.test", "https://files.example.test", "https://files.example.test")]
    [InlineData(null, "https://files.example.test", "https://files.example.test")]
    [InlineData("https://api.example.test", "", "https://api.example.test")]
    public void PreferExplicitGatewayThenConfiguredApi(string? api, string? gateway, string expected)
    {
        using var host = Host(api, gateway);
        Assert.Equal(expected, host.GetRequiredService<IOptions<ManagedFileDeliveryOptions>>().Value.Origin);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("http://api.example.test", null)]
    [InlineData("https://api.example.test", "http://elsewhere.example.test")]
    [InlineData("https://api.example.test", "https://a@example.test")]
    [InlineData("https://api.example.test", "https://files.example.test?q=1")]
    public void ObjectStorageCannotIssueWithMissingOrUntrustedAuthority(string? api, string? gateway)
    {
        using var host = Host(api, gateway);
        Assert.Throws<OptionsValidationException>(() =>
            host.GetRequiredService<IOptions<ManagedFileDeliveryOptions>>().Value);
    }

    private static ServiceProvider Host(string? api, string? gateway)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:Provider"] = "s3",
            ["OriginOptions:OriginUrl"] = api,
            ["Files:PublicDelivery:Origin"] = gateway
        }).Build();
        return new ServiceCollection().AddManagedFileDelivery(configuration).BuildServiceProvider();
    }
}
