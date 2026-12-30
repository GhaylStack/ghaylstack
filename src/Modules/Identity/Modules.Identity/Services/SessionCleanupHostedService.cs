using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Services;

public sealed class SessionCleanupHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<SessionCleanupHostedService> logger,
    TimeProvider timeProvider) : BackgroundService
{
    private static readonly Action<ILogger, Exception?> DiscoveryFailed =
        LoggerMessage.Define(LogLevel.Error, new EventId(1, nameof(DiscoveryFailed)),
            "Session cleanup could not enumerate tenants.");

    private static readonly Action<ILogger, Exception?> TenantFailed =
        LoggerMessage.Define(LogLevel.Warning, new EventId(2, nameof(TenantFailed)),
            "Session cleanup failed in a tenant scope.");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromHours(1), timeProvider, stoppingToken).ConfigureAwait(false);
                await CleanupExpiredSessionsAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                // Exception details from a tenant store may contain configuration or connection strings.
                DiscoveryFailed(logger, null);
            }
        }
    }

    internal async Task CleanupExpiredSessionsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<AppTenantInfo> tenants;
        await using (var catalog = scopeFactory.CreateAsyncScope())
        {
            var store = catalog.ServiceProvider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
            var records = await store.GetAllAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            tenants = TenantEnumeration.MaterializeTenants(records);
        }

        var cutoff = timeProvider.GetUtcNow().UtcDateTime.AddDays(-30);
        foreach (var tenant in tenants)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await DeleteExpiredAsync(tenant, cutoff, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                TenantFailed(logger, null);
            }
        }
    }

    private async Task DeleteExpiredAsync(AppTenantInfo tenant, DateTime cutoff, CancellationToken cancellationToken)
    {
        string tenantId = AccountScope.RequireTenant(tenant.Id);
        await using var scope = scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var previous = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>().MultiTenantContext;
        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            var db = services.GetRequiredService<IdentityDbContext>();
            if (db.TenantInfo?.Id != tenantId)
            {
                throw new UnauthorizedException().Localized<SharedResources>("Error.InvalidTenant");
            }

            await db.UserSessions
                .Where(session => EF.Property<string>(session, "TenantId") == tenantId && session.ExpiresAt < cutoff)
                .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }
}
