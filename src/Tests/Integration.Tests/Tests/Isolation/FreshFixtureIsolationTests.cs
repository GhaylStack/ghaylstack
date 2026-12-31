using GhaylStack.Tests.Fresh;
using GhaylStack.Framework.Storage.S3;
using Integration.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Integration.Tests.Tests.Isolation;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class FreshFixtureIsolationTests(GhaylWebApplicationFactory factory)
{
    [Theory]
    [InlineData("http://localhost")]
    [InlineData("https://localhost:19342")]
    [InlineData("http://unconfigured.invalid:19000")]
    [InlineData("http://127.0.0.1:19342/foreign")]
    [InlineData("http://localhost:19342?unowned=true")]
    [InlineData("http://localhost:19342#foreign")]
    public void Unowned_object_store_locations_are_refused_without_a_request(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        Assert.Throws<InvalidOperationException>(() => FreshStorage.RequireLoopback(target));
    }

    [Fact]
    public void Only_the_current_fixture_target_is_accepted()
    {
        var services = factory.Services;
        Assert.True(services.GetRequiredService<IHostEnvironment>().IsDevelopment());
        var config = services.GetRequiredService<IConfiguration>();
        var owns = services.GetRequiredKeyedService<Func<string?, bool>>("FreshInstallationDatabase");
        var target = config["DatabaseOptions:ConnectionString"];
        Assert.False(string.IsNullOrWhiteSpace(target));
        Assert.True(owns(target));
        Assert.False(owns(null));
        Assert.False(owns(string.Empty));
        Assert.False(owns("Host=unconfigured.invalid"));
        Assert.False(owns(string.Concat(target, ";Database=unowned")));
        Assert.True(string.IsNullOrEmpty(config["CachingOptions:Redis"]));
    }

    [Fact]
    public void Storage_configuration_and_the_resolved_provider_use_the_fixture_endpoint()
    {
        var services = factory.Services;
        var settings = services.GetRequiredService<IConfiguration>();
        var storage = services.GetRequiredService<IOptions<S3StorageOptions>>().Value;
        var endpoint = factory.S3ServiceUrl;
        Assert.Equal(endpoint, settings["Storage:S3:ServiceUrl"]);
        Assert.Equal(endpoint, storage.ServiceUrl);
        Assert.Equal(endpoint, storage.PresignServiceUrl);
        Assert.Equal(GhaylWebApplicationFactory.S3Bucket, storage.Bucket);
        Assert.True(storage.ForcePathStyle);
        Assert.False(storage.PublicRead);
    }
}
