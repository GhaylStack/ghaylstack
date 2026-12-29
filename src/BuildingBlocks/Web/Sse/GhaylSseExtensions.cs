using GhaylStack.Framework.Core.Common;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;

namespace GhaylStack.Framework.Web.Sse;

public static class GhaylSseExtensions
{
    public static IServiceCollection AddGhaylSse(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<SseConnectionManager>();
        services.TryAddScoped<ISseTokenService>(provider =>
        {
            var configuration = provider.GetService<IConfiguration>();
            return new SseTokenService(
                provider.GetRequiredService<IDistributedCache>(),
                provider.GetService<IConnectionMultiplexer>(),
                RedisKeyPrefix.Normalize(configuration?[RedisKeyPrefix.ConfigurationKey]));
        });
        return services;
    }
}
