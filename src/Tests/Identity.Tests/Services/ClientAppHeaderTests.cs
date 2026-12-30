using GhaylStack.Modules.Identity.Features.v1.Tokens.TokenGeneration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;

namespace Identity.Tests.Services;

public sealed class ClientAppHeaderTests
{
    private const string Key = "Identity:Compatibility:AppHintHeader";
    private const string Headers = "CorsOptions:AllowedHeaders:";

    [Theory]
    [InlineData("Authorization")]
    [InlineData("")]
    [InlineData("X-Guest_App")]
    [InlineData("X--App")]
    [InlineData("X-Bad--Value-App")]
    [InlineData("X-Bad\r\nHeader-App")]
    [InlineData("X-GHAYL-app")]
    [InlineData("X-عميل-App")]
    [InlineData("X-Sample-App")]
    [InlineData("X-Another-App")]
    public async Task AliasSettingsAreRefusedBeforeAnyRouteIsAdded(string value)
    {
        var settings = new Dictionary<string, string?>
        {
            [Key] = value,
            [Headers + "0"] = GenerateTokenEndpoint.GhaylAppHeader,
            [Headers + "1"] = "tenant"
        };

        await VerifyFailureAsync(settings);
    }

    [Theory]
    [InlineData("X-Other-App")]
    [InlineData("X-App")]
    [InlineData("X--App")]
    [InlineData("X-a-b-App")]
    [InlineData("*")]
    [InlineData("x-ghayl-app")]
    [InlineData("Tenant")]
    [InlineData("tenant ")]
    [InlineData(" X-Ghayl-App")]
    [InlineData("")]
    public async Task AnInvalidOverlayCannotExtendARestrictedBase(string additional)
    {
        await VerifyFailureAsync(new Dictionary<string, string?> { [Headers + "2"] = additional });
    }

    [Fact]
    public async Task CompetingConfigurationSourcesCannotEraseAnExplicitCompatibilitySetting()
    {
        await VerifyFailureAsync(new Dictionary<string, string?> { [Key] = null });
    }

    private static async Task VerifyFailureAsync(Dictionary<string, string?> overlay)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [Headers + "0"] = "tenant",
            [Headers + "1"] = GenerateTokenEndpoint.GhaylAppHeader
        }).AddInMemoryCollection(overlay);
        await using var app = builder.Build();
        var routes = (IEndpointRouteBuilder)app;
        int before = routes.DataSources.Sum(source => source.Endpoints.Count);
        Should.Throw<InvalidOperationException>(() => routes.MapGenerateTokenEndpoint());
        routes.DataSources.Sum(source => source.Endpoints.Count).ShouldBe(before);
    }

    [Theory]
    [InlineData("X-Ghayl-App")]
    [InlineData("x-ghayl-app")]
    [InlineData("X-GHAYL-App")]
    [InlineData("x-GHAyl-APP")]
    public async Task TheHeaderNameIsCaseInsensitiveAcrossIndependentBuilders(string canonical)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [Headers + "0"] = canonical,
            [Headers + "1"] = "X-Requested-With"
        });
        await using var app = builder.Build();
        app.MapGenerateTokenEndpoint().ShouldNotBeNull();
    }
}
