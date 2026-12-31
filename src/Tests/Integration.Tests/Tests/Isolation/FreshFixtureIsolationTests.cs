// Detached companion for Integration.Tests in the disposable fresh experiment only.
// The owning fixture provisions its disposable services before these assertions run.
using GhaylStack.Framework.Storage.S3;
using Integration.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Integration.Tests.Tests.Isolation;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class FreshFixtureIsolationTests(GhaylWebApplicationFactory factory)
{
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
        Assert.True(string.Equals(settings["Storage:S3:ServiceUrl"], endpoint, StringComparison.Ordinal));
        Assert.True(string.Equals(storage.ServiceUrl, endpoint, StringComparison.Ordinal));
        Assert.True(string.IsNullOrWhiteSpace(storage.PresignServiceUrl) ||
            string.Equals(storage.PresignServiceUrl, endpoint, StringComparison.Ordinal));
        Assert.True(string.Equals(storage.Bucket, GhaylWebApplicationFactory.S3Bucket, StringComparison.Ordinal));
        Assert.True(storage.ForcePathStyle);
        Assert.False(storage.PublicRead);
    }
}
