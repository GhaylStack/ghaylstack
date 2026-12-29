using System.Diagnostics.CodeAnalysis;
using GhaylStack.Framework.Core.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace GhaylStack.Framework.Quota;

[SuppressMessage("Naming", "CA1724", Justification = "Extensions is the published quota registration type.")]
public static class Extensions
{
    private const string RetentionError = "QuotaOptions:PeriodCounterRetentionDays must be non-negative.";

    public static IServiceCollection AddHeroQuotas(this IServiceCollection services, IConfiguration configuration)
        => services.AddGhaylQuotas(configuration);

    public static IApplicationBuilder UseHeroQuotas(this IApplicationBuilder app)
        => app.UseGhaylQuotas();

    public static IApplicationBuilder UseGhaylQuotas(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<QuotaEnforcementMiddleware>();
    }

    public static IServiceCollection AddGhaylQuotas(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(nameof(QuotaOptions));
        var settings = section.Get<QuotaOptions>() ?? new QuotaOptions();
        string? prefix = string.IsNullOrEmpty(settings.KeyPrefix)
            ? configuration[RedisKeyPrefix.ConfigurationKey] ?? settings.KeyPrefix
            : settings.KeyPrefix;
        // Validate before selecting a provider. Only the Redis key writer adds delimiters.
        _ = RedisKeyPrefix.Normalize(prefix);
        if (settings.PeriodCounterRetentionDays < 0)
        {
            throw new InvalidOperationException(RetentionError);
        }

        services.AddOptions<QuotaOptions>()
            .Bind(section)
            .PostConfigure(options => options.KeyPrefix = prefix)
            .Validate(static options => options.PeriodCounterRetentionDays >= 0, RetentionError)
            .ValidateOnStart();
        services.AddSingleton(static provider => provider.GetRequiredService<IOptions<QuotaOptions>>().Value);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<QuotaPlanResolver>();
        services.AddTransient<QuotaEnforcementMiddleware>();
        services.AddLogging();

        if (!settings.Enabled)
        {
            return services.AddScoped<IQuotaService, NoopQuotaService>();
        }

        if (string.IsNullOrWhiteSpace(settings.Redis))
        {
            services.TryAddSingleton<InMemoryQuotaStore>();
            return services.AddScoped<IQuotaService, InMemoryQuotaService>();
        }

        return AddRedisQuotas(services, settings.Redis, configuration);
    }

    private static IServiceCollection AddRedisQuotas(
        IServiceCollection services, string endpoint, IConfiguration configuration)
    {
        var connection = ConfigurationOptions.Parse(endpoint);
        connection.AbortOnConnectFail = false;
        string? cacheEndpoint = configuration["CachingOptions:Redis"];
        if (string.IsNullOrWhiteSpace(cacheEndpoint)
            || (string.Equals(endpoint, cacheEndpoint, StringComparison.Ordinal)
                && configuration.GetValue<bool?>("CachingOptions:EnableSsl").GetValueOrDefault(connection.Ssl) == connection.Ssl))
        {
            services.TryAddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(connection.Clone()));
            return services.AddScoped<IQuotaService, RedisQuotaService>();
        }

        // A distinct cache deployment must retain its own unkeyed connection in either
        // registration order. Key only the quota connection, once per service provider.
        services.TryAddKeyedSingleton<IConnectionMultiplexer>(
            typeof(RedisQuotaService), (_, _) => ConnectionMultiplexer.Connect(connection.Clone()));
        return services.AddScoped<IQuotaService>(static provider =>
            ActivatorUtilities.CreateInstance<RedisQuotaService>(provider,
                provider.GetRequiredKeyedService<IConnectionMultiplexer>(typeof(RedisQuotaService))));
    }
}
