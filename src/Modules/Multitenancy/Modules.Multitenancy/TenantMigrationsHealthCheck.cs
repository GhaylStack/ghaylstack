using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Multitenancy.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace GhaylStack.Modules.Multitenancy;

public sealed class TenantMigrationsHealthCheck(IServiceScopeFactory scopeFactory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var data = new Dictionary<string, object>(StringComparer.Ordinal);
        IReadOnlyList<AppTenantInfo> catalog;
        try
        {
            var scope = scopeFactory.CreateAsyncScope();
            await using var lifetime = scope.ConfigureAwait(false);
            var store = scope.ServiceProvider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
            catalog = (await store.GetAllAsync().ConfigureAwait(false)).MaterializeTenants();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Tenant catalog unavailable.");
        }

        var unhealthy = false;
        foreach (var tenant in catalog)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var pending = await InspectAsync(tenant, cancellationToken).ConfigureAwait(false);
                unhealthy |= pending.Length != 0;
                data[tenant.Id] = new
                {
                    tenant.Name,
                    tenant.IsActive,
                    tenant.ValidUpto,
                    HasPendingMigrations = pending.Length != 0,
                    PendingMigrations = pending
                };
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                unhealthy = true;
                data[tenant.Id] = new
                {
                    tenant.Name,
                    tenant.IsActive,
                    tenant.ValidUpto,
                    HasPendingMigrations = false,
                    PendingMigrations = Array.Empty<string>(),
                    Error = "Unable to read migration status."
                };
            }
        }

        return unhealthy
            ? HealthCheckResult.Unhealthy("Tenant migrations require attention.", data: data)
            : HealthCheckResult.Healthy("Tenant migrations are current.", data);
    }

    private async Task<string[]> InspectAsync(AppTenantInfo tenant, CancellationToken ct)
    {
        var scope = scopeFactory.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var services = scope.ServiceProvider;
        using var lease = TenantContextLease<AppTenantInfo>.Enter(
            services.GetRequiredService<IMultiTenantContextSetter>(), tenant);
        var db = services.GetRequiredService<TenantDbContext>();
        var migrations = await db.Database.GetPendingMigrationsAsync(ct).ConfigureAwait(false);
        return migrations.ToArray();
    }
}
