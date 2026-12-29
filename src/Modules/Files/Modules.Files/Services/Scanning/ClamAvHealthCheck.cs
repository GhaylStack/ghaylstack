using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace GhaylStack.Modules.Files.Services.Scanning;

internal sealed class ClamAvHealthCheck(
    ClamAvConnectionSettings? endpoint,
    IServiceProviderIsService? registrations) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Do not construct tenant-scoped services outside a tenant just to probe readiness.
        if (endpoint is null || registrations is null ||
            !registrations.IsService(typeof(IStorageService)) ||
            !registrations.IsService(typeof(IMultiTenantContextAccessor<AppTenantInfo>)))
        {
            return HealthCheckResult.Unhealthy();
        }

        try
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(TimeSpan.FromSeconds(Math.Min(3, endpoint.Timeout.TotalSeconds)));

            if (!endpoint.TryEnter()) return HealthCheckResult.Unhealthy();
            var status = await ProbeAsync(endpoint, budget.Token).WaitAsync(budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            return status == ScanStatus.Clean ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return HealthCheckResult.Unhealthy();
        }
    }

    private static async Task<ScanStatus> ProbeAsync(ClamAvConnectionSettings scanner, CancellationToken token)
    {
        try
        {
            // A PONG alone does not exercise the configured scan command. Send no tenant data.
            using var probe = new MemoryStream([0x41], writable: false);
            var (status, _) = await ClamAvProtocol.ScanAsync(scanner, probe, probe.Length, token);
            return status;
        }
        finally
        {
            scanner.Exit();
        }
    }
}
