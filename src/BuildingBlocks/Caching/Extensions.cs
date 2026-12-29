using System.Diagnostics.CodeAnalysis;
using GhaylStack.Framework.Core.Common;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.StackExchangeRedis;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace GhaylStack.Framework.Caching;

[SuppressMessage("Naming", "CA1724", Justification = "Extensions is the published type for host registration.")]
public static class Extensions
{
    /// <summary>Compatibility entry point for hosts using the released registration name.</summary>
    public static IServiceCollection AddHeroCaching(this IServiceCollection services, IConfiguration configuration)
        => services.AddGhaylCaching(configuration);

    public static IServiceCollection AddGhaylCaching(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(nameof(CachingOptions));
        var settings = section.Get<CachingOptions>() ?? new CachingOptions();
        var prefix = RedisKeyPrefix.Normalize(settings.KeyPrefix);

        services.Configure<CachingOptions>(section);
        if (string.IsNullOrWhiteSpace(settings.Redis))
        {
            services.AddDistributedMemoryCache();
        }
        else
        {
            RegisterRedis(services, settings, prefix);
        }

        // Keep Microsoft's implementation and its lifetime under a private DI key.
        // Using the default options name also honors application-level configuration.
        services.AddKeyedHybridCache(typeof(ObservableHybridCache), Options.DefaultName, hybrid =>
        {
            hybrid.MaximumKeyLength = settings.MaximumKeyLength;
            hybrid.MaximumPayloadBytes = settings.MaximumPayloadBytes;
            hybrid.DefaultEntryOptions = new HybridCacheEntryOptions
            {
                Expiration = settings.DefaultExpiration,
                LocalCacheExpiration = settings.DefaultLocalCacheExpiration
            };
        });
        return services.AddSingleton<HybridCache>(static provider =>
            new ObservableHybridCache(provider.GetRequiredKeyedService<HybridCache>(typeof(ObservableHybridCache))));
    }

    private static void RegisterRedis(IServiceCollection services, CachingOptions settings, string prefix)
    {
        var connection = ConfigurationOptions.Parse(settings.Redis);
        connection.AbortOnConnectFail = false;
        if (settings.EnableSsl is bool ssl)
        {
            connection.Ssl = ssl;
        }

        // The provider owns the connection. Resolving options must not open a socket.
        services.TryAddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(connection.Clone()));
        services.AddStackExchangeRedisCache(cache =>
        {
            cache.InstanceName = prefix;
            cache.ConfigurationOptions = connection.Clone();
        });
        services.AddOptions<RedisCacheOptions>().Configure<IServiceProvider>(static (cache, provider) =>
            cache.ConnectionMultiplexerFactory = () => Task.FromResult(provider.GetRequiredService<IConnectionMultiplexer>()));
        services.TryAddSingleton(static provider => (IBufferDistributedCache)provider.GetRequiredService<IDistributedCache>());

        services.AddDataProtection().SetApplicationName("GhaylStack");
        services.AddOptions<KeyManagementOptions>().Configure<IServiceProvider>((keys, provider) =>
            keys.XmlRepository = new RedisXmlRepository(
                () => provider.GetRequiredService<IConnectionMultiplexer>().GetDatabase(),
                prefix + "DataProtection-Keys"));
    }
}
