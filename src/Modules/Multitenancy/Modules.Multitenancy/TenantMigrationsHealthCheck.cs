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
            cancellationToken.ThrowIfCancellationRequested();
            return HealthCheckResult.Unhealthy("Error probing tenant catalog.");
        }

        var pendingMigrations = false;
        var probeFailed = false;
        foreach (var tenant in catalog)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var pending = await InspectAsync(tenant, cancellationToken).ConfigureAwait(false);
                pendingMigrations |= pending.Length != 0;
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
                probeFailed = true;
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

        cancellationToken.ThrowIfCancellationRequested();
        const string migrationAction = "Pending tenant migrations. Run GhaylStack.DbMigrator.";
        const string failure = "Error probing tenant migration status.";
        return (pendingMigrations, probeFailed) switch
        {
            (true, true) => HealthCheckResult.Unhealthy(failure + " " + migrationAction, data: data),
            (true, false) => HealthCheckResult.Unhealthy(migrationAction, data: data),
            (false, true) => HealthCheckResult.Unhealthy(failure, data: data),
            _ => HealthCheckResult.Healthy("Tenant migrations are current.", data)
        };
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
