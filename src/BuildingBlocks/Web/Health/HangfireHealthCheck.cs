using Hangfire;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace GhaylStack.Framework.Web.Health;

public sealed class HangfireHealthCheck : IHealthCheck
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031",
        Justification = "The health contract returns Unhealthy with the captured provider exception for any failed probe.")]
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            _ = JobStorage.Current;
            return Task.FromResult(HealthCheckResult.Healthy("Hangfire storage is accessible."));
        }
        catch (Exception failure)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("Hangfire storage is not accessible.", failure));
        }
    }
}
