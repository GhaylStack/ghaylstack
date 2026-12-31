using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace GhaylStack.Framework.Web.Health;

/// <summary>Checks whether the distributed cache can write and remove a short-lived entry.</summary>
public sealed class RedisHealthCheck : IHealthCheck
{
    private const string ProbeKey = "__health_check__";
    private readonly IDistributedCache _cache;

    /// <summary>Creates a health check for the supplied cache.</summary>
    public RedisHealthCheck(IDistributedCache cache)
    {
        _cache = cache;
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "The health contract reports every provider exception, including cancellation, as an unhealthy result.")]
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await ProbeAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return HealthCheckResult.Unhealthy("Redis is not accessible.", exception);
        }

        return HealthCheckResult.Healthy("Redis is accessible.");
    }

    private async Task ProbeAsync(CancellationToken cancellationToken)
    {
        var lifetime = new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(5)
        };

        await _cache.SetAsync(ProbeKey, "ok"u8.ToArray(), lifetime, cancellationToken).ConfigureAwait(false);
        await _cache.RemoveAsync(ProbeKey, cancellationToken).ConfigureAwait(false);
    }
}
