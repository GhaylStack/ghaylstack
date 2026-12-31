using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Services;

public sealed class SessionCleanupHostedService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private static readonly Action<ILogger, Exception?> DiscoveryFailed = LoggerMessage.Define(
        LogLevel.Error, new EventId(1, nameof(DiscoveryFailed)), "Session cleanup discovery failed.");

    private static readonly Action<ILogger, Exception?> TenantFailed = LoggerMessage.Define(
        LogLevel.Warning, new EventId(2, nameof(TenantFailed)), "Session cleanup failed for a tenant.");

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<SessionCleanupHostedService> _logger;
    private readonly TimeProvider _clock;

    public SessionCleanupHostedService(
        IServiceScopeFactory scopeFactory,
        ILogger<SessionCleanupHostedService> logger,
        TimeProvider timeProvider)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _clock = timeProvider;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Arm the next one-shot delay only after the preceding attempt has finished.
        while (await WaitForIntervalAsync(stoppingToken))
        {
            await RunScheduledCycleAsync(stoppingToken);
        }
    }

    private async Task<bool> WaitForIntervalAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Interval, _clock, stoppingToken);
                // Shutdown can race timer completion before the continuation resumes.
                return !stoppingToken.IsCancellationRequested;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception)
            {
                // A failed timer must not authorize an early cleanup.
                DiscoveryFailed(_logger, null);
            }
        }

        return false;
    }

    private async Task RunScheduledCycleAsync(CancellationToken stoppingToken)
    {
        try
        {
            await CleanupExpiredSessionsAsync(stoppingToken);
        }
        catch (Exception failure)
        {
            if (failure is OperationCanceledException && stoppingToken.IsCancellationRequested)
            {
                return;
            }

            DiscoveryFailed(_logger, null);
        }
    }

    internal async Task CleanupExpiredSessionsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IEnumerable<AppTenantInfo> tenants;
        await using (var catalog = _scopeFactory.CreateAsyncScope())
        {
            var store = catalog.ServiceProvider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
            var records = await store.GetAllAsync();
            cancellationToken.ThrowIfCancellationRequested();
            tenants = TenantEnumeration.MaterializeTenants(records);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var cutoff = _clock.GetUtcNow().UtcDateTime.AddDays(-30);
        foreach (var tenant in tenants)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await DeleteForTenantAsync(tenant, cutoff, cancellationToken);
            }
            catch (Exception)
            {
                cancellationToken.ThrowIfCancellationRequested();
                TenantFailed(_logger, null);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private async Task DeleteForTenantAsync(AppTenantInfo tenant, DateTime cutoff, CancellationToken ct)
    {
        var id = tenant.Id;
        if (string.IsNullOrWhiteSpace(id))
        {
            throw SessionWriteScope.InvalidTenant();
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var accessor = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        var previous = accessor.MultiTenantContext;
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            ct.ThrowIfCancellationRequested();
            var db = services.GetRequiredService<IdentityDbContext>();
            var sessions = new SessionWriteScope(db, accessor);
            var selected = sessions.RequireTenant(ct, id);
            await sessions.Sessions(selected)
                .Where(row => row.ExpiresAt < cutoff)
                .ExecuteDeleteAsync(ct);
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }
}
