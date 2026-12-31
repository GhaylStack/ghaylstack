using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Services;

public sealed class SessionCleanupHostedService : BackgroundService
{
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
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Measure the interval from completion, including slow or failed attempts.
                await Task.Delay(TimeSpan.FromHours(1), _clock, stoppingToken);
                await CleanupExpiredSessionsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                DiscoveryFailed(_logger, null);
            }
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
            throw InvalidTenant();
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var accessor = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        var previous = accessor.MultiTenantContext;
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo> { TenantInfo = tenant };
            ct.ThrowIfCancellationRequested();
            var db = services.GetRequiredService<IdentityDbContext>();
            if (db.TenantInfo?.Id != id || accessor.MultiTenantContext.TenantInfo?.Id != id)
            {
                throw InvalidTenant();
            }

            await db.Set<UserSession>()
                .Where(row => EF.Property<string>(row, "TenantId") == id && row.ExpiresAt < cutoff)
                .ExecuteDeleteAsync(ct);
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }

    private static UnauthorizedException InvalidTenant() =>
        new(typeof(SharedResources), "Error.InvalidTenant", "Invalid tenant.");
}
