using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.StackExchangeRedis;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Xunit;

namespace GhaylStack.Framework.Caching.Tests.Independent;

public sealed class CacheCompositionTests
{
    [Fact]
    public void BothEntryPointsRequireServiceAndConfigurationArguments()
    {
        using var config = new ConfigurationManager();
        IServiceCollection missing = null!;
        var services = new ServiceCollection();
        Assert.Throws<ArgumentNullException>("configuration", () => services.AddGhaylCaching(null!));
        Assert.Throws<ArgumentNullException>("services", () => missing.AddGhaylCaching(config));
        Assert.Throws<ArgumentNullException>("configuration", () => services.AddHeroCaching(null!));
        Assert.Throws<ArgumentNullException>("services", () => missing.AddHeroCaching(config));
    }

    [Fact]
    public void BareCollectionResolvesDefaultsAndOneCachePerHost()
    {
        using var config = new ConfigurationManager { ["MaximumKeyLength"] = "8" };
        var services = new ServiceCollection();
        Assert.Same(services, services.AddHeroCaching(config));
        using var host = Build(services);

        var actual = OptionsFor<CachingOptions>(host);
        Assert.Empty(actual.Redis);
        Assert.Empty(actual.KeyPrefix);
        Assert.Null(actual.EnableSsl);
        Assert.Equal(TimeSpan.FromHours(1), actual.DefaultExpiration);
        Assert.Equal(TimeSpan.FromMinutes(2), actual.DefaultLocalCacheExpiration);
        Assert.Equal(1024, actual.MaximumKeyLength);
        Assert.Equal(1_048_576, actual.MaximumPayloadBytes);
        Assert.IsType<MemoryDistributedCache>(host.GetRequiredService<IDistributedCache>());
        Assert.Null(host.GetService<IConnectionMultiplexer>());
        Assert.Same(host.GetRequiredService<HybridCache>(), Assert.Single(host.GetServices<HybridCache>()));
    }

    [Fact]
    public void NamedSectionControlsGlobalAndLocalLimits()
    {
        using var config = new ConfigurationManager
        {
            ["CachingOptions:MaximumKeyLength"] = "300",
            ["CachingOptions:MaximumPayloadBytes"] = "65000",
            ["CachingOptions:DefaultExpiration"] = "00:07:00",
            ["CachingOptions:DefaultLocalCacheExpiration"] = "00:00:13",
            ["CachingOptions:KeyPrefix"] = "Test:Blue::",
            ["CachingOptions:EnableSsl"] = "false"
        };
        var services = new ServiceCollection();
        Assert.Same(services, services.AddGhaylCaching(config));
        using var host = Build(services);
        var bound = OptionsFor<CachingOptions>(host);
        var actual = OptionsFor<HybridCacheOptions>(host);

        Assert.Equal("Test:Blue::", bound.KeyPrefix);
        Assert.False(bound.EnableSsl);
        Assert.Equal(300, actual.MaximumKeyLength);
        Assert.Equal(65_000, actual.MaximumPayloadBytes);
        Assert.Equal(TimeSpan.FromMinutes(7), actual.DefaultEntryOptions?.Expiration);
        Assert.Equal(TimeSpan.FromSeconds(13), actual.DefaultEntryOptions?.LocalCacheExpiration);
    }

    [Theory]
    [InlineData("foo bar")]
    [InlineData(" bar")]
    [InlineData("a\u0001b")]
    [InlineData("x{y")]
    [InlineData("x}y")]
    public void InvalidPrefixFailsBeforeRegistrationEvenInMemory(string prefix)
    {
        using var config = new ConfigurationManager { ["CachingOptions:KeyPrefix"] = prefix };
        var services = new ServiceCollection();
        Assert.Throws<InvalidOperationException>(() => services.AddGhaylCaching(config));
        Assert.Empty(services);
    }

    [Theory]
    [InlineData("Group:Blue::", "Group:Blue:", "true", null, true)]
    [InlineData("Group", "Group:", "false", "true", true)]
    [InlineData(":::", "", "true", "false", false)]
    [InlineData("", "", "false", null, false)]
    public async Task RedisAndKeyRingShareHostSettingsWithoutConnecting(
        string prefix, string expectedPrefix, string ssl, string? sslOverride, bool expectedSsl)
    {
        using var config = new ConfigurationManager
        {
            ["CachingOptions:Redis"] = $"localhost:6387,ssl={ssl},defaultDatabase=4,connectTimeout=17,abortConnect=true",
            ["CachingOptions:EnableSsl"] = sslOverride,
            ["CachingOptions:KeyPrefix"] = prefix
        };
        var services = new ServiceCollection().AddGhaylCaching(config);
        var mux = Assert.Single(services, static service => service.ServiceType == typeof(IConnectionMultiplexer));
        Assert.Equal(ServiceLifetime.Singleton, mux.Lifetime);

        // Resolve both lazy callbacks up to the same DI boundary. Opening a socket would be a test defect.
        var blocked = new InvalidOperationException("No live connections in component tests.");
        services.AddSingleton<IConnectionMultiplexer>(_ => throw blocked);
        using var first = Build(services);
        using var second = Build(services);
        var cache = first.GetRequiredService<IDistributedCache>();
        Assert.IsAssignableFrom<RedisCache>(cache);
        Assert.Same(cache, first.GetRequiredService<IBufferDistributedCache>());
        Assert.NotSame(cache, second.GetRequiredService<IDistributedCache>());

        var redis = OptionsFor<RedisCacheOptions>(first);
        Assert.NotNull(redis.ConnectionMultiplexerFactory);
        Assert.Equal(expectedPrefix, redis.InstanceName);
        var endpoint = Assert.IsType<ConfigurationOptions>(redis.ConfigurationOptions);
        Assert.Equal(expectedSsl, endpoint.Ssl);
        Assert.False(endpoint.AbortOnConnectFail);
        Assert.Equal(4, endpoint.DefaultDatabase);
        Assert.Equal(17, endpoint.ConnectTimeout);
        Assert.NotSame(endpoint, OptionsFor<RedisCacheOptions>(second).ConfigurationOptions);
        Assert.Equal("GhaylStack", OptionsFor<DataProtectionOptions>(first).ApplicationDiscriminator);
        var repository = Assert.IsType<RedisXmlRepository>(OptionsFor<KeyManagementOptions>(first).XmlRepository);
        Assert.Same(blocked, await Assert.ThrowsAsync<InvalidOperationException>(redis.ConnectionMultiplexerFactory));
        Assert.Same(blocked, Assert.Throws<InvalidOperationException>(() => repository.GetAllElements()));
    }

    private static T OptionsFor<T>(ServiceProvider host) where T : class
        => host.GetRequiredService<IOptions<T>>().Value;

    private static ServiceProvider Build(IServiceCollection services)
        => services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
}
