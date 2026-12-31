using Integration.Middleware.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Middleware.Tests.Tests;

[Collection(MiddlewareCollectionDefinition.Name)]
public sealed class FixtureOwnershipTests(MiddlewareWebApplicationFactory factory)
{
    [Fact]
    public void BothStorageClientsUseThePrivateMiddlewareFixture()
    {
        var services = factory.Services;
        var settings = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<
            GhaylStack.Framework.Storage.S3.S3StorageOptions>>().Value;
        Assert.Equal(factory.S3ServiceUrl, settings.ServiceUrl);
        Assert.Equal(factory.S3ServiceUrl, settings.PresignServiceUrl);
        Assert.Equal("ghayl-middleware-test-uploads", settings.Bucket);
        Assert.True(settings.ForcePathStyle);
        Assert.False(settings.PublicRead);
        using var scope = services.CreateScope();
        var storage = scope.ServiceProvider.GetRequiredService<GhaylStack.Framework.Storage.Services.IStorageService>();
        Assert.IsType<GhaylStack.Framework.Storage.S3.S3StorageService>(storage);
    }

    [Fact]
    public void DatabaseGuardRejectsMissingAndReconfiguredTargets()
    {
        var services = factory.Services;
        var owns = services.GetRequiredKeyedService<Func<string?, bool>>("FreshInstallationDatabase");
        var active = services.GetRequiredService<IConfiguration>()["DatabaseOptions:ConnectionString"];

        string.IsNullOrWhiteSpace(active).ShouldBeFalse();
        owns(active).ShouldBeTrue();
        owns(null).ShouldBeFalse();
        owns(string.Empty).ShouldBeFalse();
        owns("Host=localhost").ShouldBeFalse();
        owns(string.Concat(active, ";Database=other")).ShouldBeFalse();
    }
}
