using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Web.HttpResilience;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1724", Justification = "Existing callers use the fully qualified Extensions class.")]
public static class Extensions
{
    public static IHttpClientBuilder AddGhaylResilience(this IHttpClientBuilder builder, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);

        var policy = new HttpResilienceOptions();
        configuration.GetSection(nameof(HttpResilienceOptions)).Bind(policy);
        if (!policy.Enabled)
        {
            return builder;
        }

        builder.AddStandardResilienceHandler(options =>
        {
            options.Retry.MaxRetryAttempts = policy.MaxRetryAttempts;
            options.Retry.Delay = policy.MedianFirstRetryDelay;
            options.TotalRequestTimeout.Timeout = policy.TotalTimeout;
            options.AttemptTimeout.Timeout = policy.AttemptTimeout;
            options.CircuitBreaker.BreakDuration = policy.CircuitBreakerBreakDuration;
            options.CircuitBreaker.FailureRatio = policy.CircuitBreakerFailureRatio;
            options.CircuitBreaker.MinimumThroughput = policy.CircuitBreakerMinimumThroughput;
            // A circuit sample must span at least two attempts.
            var minimumWindow = policy.AttemptTimeout * 2;
            if (options.CircuitBreaker.SamplingDuration < minimumWindow)
            {
                options.CircuitBreaker.SamplingDuration = minimumWindow;
            }
        });
        return builder;
    }

    // Public compatibility entry point for existing clients.
    public static IHttpClientBuilder AddHeroResilience(this IHttpClientBuilder builder, IConfiguration configuration)
        => builder.AddGhaylResilience(configuration);
}
