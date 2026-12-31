using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;

namespace GhaylStack.Framework.Web.HttpResilience;

/// <summary>Registers outbound HTTP resilience policies for a client.</summary>
[SuppressMessage("Naming", "CA1724:Type names should not match namespaces",
    Justification = "Extensions is the existing public type used by callers of AddGhaylResilience.")]
public static partial class Extensions
{
    /// <summary>Applies the configured standard handler when resilience is enabled.</summary>
    /// <returns>The supplied client builder.</returns>
    public static IHttpClientBuilder AddGhaylResilience(
        this IHttpClientBuilder builder,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);

        var settings = new HttpResilienceOptions();
        configuration.GetSection(nameof(HttpResilienceOptions)).Bind(settings);
        if (settings.Enabled)
        {
            builder.AddStandardResilienceHandler(handler => ApplyPolicies(handler, settings));
        }

        return builder;
    }

    private static void ApplyPolicies(HttpStandardResilienceOptions handler, HttpResilienceOptions settings)
    {
        handler.Retry.MaxRetryAttempts = settings.MaxRetryAttempts;
        handler.Retry.Delay = settings.MedianFirstRetryDelay;
        handler.TotalRequestTimeout.Timeout = settings.TotalTimeout;
        handler.AttemptTimeout.Timeout = settings.AttemptTimeout;

        var breaker = handler.CircuitBreaker;
        breaker.BreakDuration = settings.CircuitBreakerBreakDuration;
        breaker.MinimumThroughput = settings.CircuitBreakerMinimumThroughput;
        breaker.FailureRatio = settings.CircuitBreakerFailureRatio;
        breaker.SamplingDuration = SamplingWindow(breaker.SamplingDuration, settings.AttemptTimeout);
    }

    private static TimeSpan SamplingWindow(TimeSpan current, TimeSpan attemptTimeout)
    {
        var minimum = attemptTimeout + attemptTimeout;
        return current < minimum ? minimum : current;
    }
}
