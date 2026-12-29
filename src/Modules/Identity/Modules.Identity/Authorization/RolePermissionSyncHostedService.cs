using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Identity.Authorization;

internal sealed partial class RolePermissionSyncHostedService(
    IServiceProvider serviceProvider,
    IOptions<PermissionSyncOptions> options,
    ILogger<RolePermissionSyncHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan DiscoveryBudget = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var tenants = await DiscoverAsync(stoppingToken).ConfigureAwait(false);
        if (tenants.Length == 0)
        {
            return;
        }

        Starting(logger, tenants.Length, options.Value.RemoveRevoked);
        foreach (var tenant in tenants)
        {
            stoppingToken.ThrowIfCancellationRequested();
            try
            {
                await SynchronizeAsync(tenant, stoppingToken).ConfigureAwait(false);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                TenantFailed(logger, tenant.Id, error.GetType().Name);
            }
        }
    }

    private async Task<AppTenantInfo[]> DiscoverAsync(CancellationToken stoppingToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        budget.CancelAfter(DiscoveryBudget);
        try
        {
            while (true)
            {
                budget.Token.ThrowIfCancellationRequested();
                try
                {
                    var tenants = await ReadCatalogAsync(budget.Token).ConfigureAwait(false);
                    if (tenants.Length > 0)
                    {
                        return tenants;
                    }
                }
                catch (Exception error) when (!budget.IsCancellationRequested)
                {
                    CatalogPending(logger, error.GetType().Name);
                }

                await Task.Delay(PollInterval, budget.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested && budget.IsCancellationRequested)
        {
            CatalogTimeout(logger);
            return [];
        }
    }

    private async Task<AppTenantInfo[]> ReadCatalogAsync(CancellationToken cancellationToken)
    {
        var scope = serviceProvider.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var store = scope.ServiceProvider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
            var tenants = await store.GetAllAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
            return tenants.ToArray();
        }
    }

    private async Task SynchronizeAsync(AppTenantInfo tenant, CancellationToken cancellationToken)
    {
        var scope = serviceProvider.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var scoped = scope.ServiceProvider;
            var setter = scoped.GetRequiredService<IMultiTenantContextSetter>();
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            var syncer = scoped.GetRequiredService<RolePermissionSyncer>();
            await syncer.SyncAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(1, LogLevel.Information, "Synchronizing roles in {Count} tenants. Revocation enabled = {Enabled}.")]
    private static partial void Starting(ILogger logger, int count, bool enabled);

    [LoggerMessage(2, LogLevel.Warning, "The tenant catalog is unavailable ({ErrorType}). Retrying.")]
    private static partial void CatalogPending(ILogger logger, string errorType);

    [LoggerMessage(3, LogLevel.Warning, "The tenant catalog did not become available within two minutes.")]
    private static partial void CatalogTimeout(ILogger logger);

    [LoggerMessage(4, LogLevel.Error, "Role synchronization failed for tenant {TenantId} ({ErrorType}).")]
    private static partial void TenantFailed(ILogger logger, string? tenantId, string errorType);
}
