using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace GhaylStack.Framework.Web.Health;

public sealed class RedisHealthCheck(IDistributedCache cache) : IHealthCheck
{
    private const string ProbeKey = "__health_check__";

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031",
        Justification = "The health contract returns Unhealthy with the captured provider exception for any failed probe.")]
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var expiration = new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(5)
        };

        try
        {
            await cache.SetStringAsync(ProbeKey, "ok", expiration, cancellationToken).ConfigureAwait(false);
            await cache.RemoveAsync(ProbeKey, cancellationToken).ConfigureAwait(false);
            return HealthCheckResult.Healthy("Redis is accessible.");
        }
        catch (Exception failure)
        {
            return HealthCheckResult.Unhealthy("Redis is not accessible.", failure);
        }
    }
}
