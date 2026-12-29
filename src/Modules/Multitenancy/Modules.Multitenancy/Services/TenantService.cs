using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenants;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Multitenancy.Features.v1.GetTenants;
using GhaylStack.Modules.Multitenancy.Localization;
using GhaylStack.Modules.Multitenancy.Provisioning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Multitenancy.Services;

public sealed partial class TenantService : ITenantService
{
    private readonly IMultiTenantStore<AppTenantInfo> _store;
    private readonly DatabaseOptions _database;
    private readonly IServiceProvider _services;
    private readonly TenantDbContext _db;
    private readonly ITenantProvisioningService _provisioning;
    private readonly TimeProvider _clock;
    private readonly TenantBillingOptions _billing;
    private readonly ILogger<TenantService> _logger;

    public TenantService(IMultiTenantStore<AppTenantInfo> tenantStore, IOptions<DatabaseOptions> config,
        IServiceProvider serviceProvider, TenantDbContext dbContext, ITenantProvisioningService provisioningService,
        TimeProvider timeProvider, IOptions<TenantBillingOptions> billingOptions, ILogger<TenantService> logger)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(billingOptions);
        _database = config.Value;
        _billing = billingOptions.Value;
        _store = tenantStore;
        _services = serviceProvider;
        _db = dbContext;
        _provisioning = provisioningService;
        _clock = timeProvider;
        _logger = logger;
    }

    public async Task<bool> ExistsWithIdAsync(string id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await _store.GetAsync(id).ConfigureAwait(false) is not null;
    }

    public async Task<bool> ExistsWithNameAsync(string name, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_db is not null)
        {
            return await _db.TenantInfo.AnyAsync(x => x.Name == name, cancellationToken).ConfigureAwait(false);
        }

        var tenants = await _store.GetAllAsync().ConfigureAwait(false);
        return tenants.Any(t => string.Equals(t.Name, name, StringComparison.Ordinal));
    }

    public Task<PagedResponse<TenantDto>> GetAllAsync(GetTenantsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        // Keep sorting and paging in the provider. Never send database credentials
        // across the API, even if a projection includes them for an internal use.
        return _db.TenantInfo.AsNoTracking()
            .ApplySpecification<AppTenantInfo, TenantDto>(new GetTenantsSpecification(query))
            .Select(t => new TenantDto
            {
                Id = t.Id,
                Name = t.Name,
                AdminEmail = t.AdminEmail,
                IsActive = t.IsActive,
                ValidUpto = t.ValidUpto,
                Issuer = t.Issuer
            })
            .ToPagedResponseAsync(query, cancellationToken);
    }

    public async Task<TenantStatusDto> GetStatusAsync(string id, CancellationToken cancellationToken = default)
    {
        var tenant = await RequireTenantAsync(id, cancellationToken).ConfigureAwait(false);
        var period = Observe(tenant);
        return new TenantStatusDto
        {
            Id = tenant.Id,
            Name = tenant.Name ?? tenant.Id,
            IsActive = tenant.IsActive,
            ValidUpto = period.ValidUpto,
            HasConnectionString = !string.IsNullOrWhiteSpace(tenant.ConnectionString),
            AdminEmail = tenant.AdminEmail,
            Issuer = tenant.Issuer,
            Plan = tenant.Plan,
            ExpiryState = period.State,
            GraceEndsUtc = period.GraceEndsUtc
        };
    }

    public async Task<string> CreateAsync(string id, string name, string? connectionString, string adminEmail,
        string? issuer, string planKey, DateTime validUpto, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var shared = string.IsNullOrWhiteSpace(connectionString)
            || string.Equals(connectionString.Trim(), _database.ConnectionString?.Trim(), StringComparison.Ordinal);

        var tenant = new AppTenantInfo(id, name, shared ? string.Empty : connectionString, adminEmail, issuer)
        {
            IsActive = true,
            Plan = planKey,
            ValidUpto = DateTime.SpecifyKind(validUpto, DateTimeKind.Utc)
        };
        if (!await _store.AddAsync(tenant).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The tenant could not be added to the catalog.");
        }

        await TenantCache.RefreshAsync(TenantCache.Find(_services), tenant).ConfigureAwait(false);
        return tenant.Id;
    }

    public async Task<string> ActivateAsync(string id, CancellationToken cancellationToken)
    {
        var tenant = await RequireTenantAsync(id, cancellationToken).ConfigureAwait(false);
        if (tenant.IsActive)
        {
            throw new CustomException().Localized<MultitenancyResources>("Multitenancy.TenantAlreadyActivated", id);
        }

        await _provisioning.EnsureCanActivateAsync(id, cancellationToken).ConfigureAwait(false);
        await UpdateAsync(tenant, tenant.Activate, cancellationToken).ConfigureAwait(false);
        return $"tenant {id} is now activated";
    }

    public async Task<string> DeactivateAsync(string id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.Equals(id, MultitenancyConstants.Root.Id, StringComparison.OrdinalIgnoreCase))
        {
            throw new CustomException().Localized<MultitenancyResources>("Multitenancy.RootTenantCannotBeDeactivated");
        }

        var tenant = await RequireTenantAsync(id, cancellationToken).ConfigureAwait(false);
        if (!tenant.IsActive)
        {
            throw new CustomException().Localized<MultitenancyResources>("Multitenancy.TenantAlreadyDeactivated", id);
        }

        var tenants = await _store.GetAllAsync().ConfigureAwait(false);
        if (!tenants.Any(other => other.IsActive && !string.Equals(other.Id, tenant.Id, StringComparison.Ordinal)))
        {
            throw new CustomException().Localized<MultitenancyResources>("Multitenancy.AtLeastOneActiveTenantRequired");
        }

        await UpdateAsync(tenant, tenant.Deactivate, cancellationToken).ConfigureAwait(false);
        return $"tenant {id} is now deactivated";
    }

    public async Task<(DateTime PeriodStartUtc, DateTime ValidUpto, bool PlanChanged)> RenewAsync(
        string id, string newPlanKey, int termMonths, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newPlanKey);
        var tenant = await RequireTenantAsync(id, cancellationToken).ConfigureAwait(false);
        var (start, end) = Observe(tenant).Renew(termMonths);
        var change = !string.Equals(tenant.Plan, newPlanKey, StringComparison.OrdinalIgnoreCase);
        await UpdateAsync(tenant, () =>
        {
            tenant.SetValidity(end);
            if (change)
            {
                tenant.Plan = newPlanKey;
            }
        }, cancellationToken).ConfigureAwait(false);
        return (start, tenant.ValidUpto, change);
    }

    public async Task<DateTime> AdjustValidityAsync(string id, DateTime validUpto, CancellationToken cancellationToken = default)
    {
        var tenant = await RequireTenantAsync(id, cancellationToken).ConfigureAwait(false);
        var before = tenant.ValidUpto;
        var after = DateTime.SpecifyKind(validUpto, DateTimeKind.Utc);
        await UpdateAsync(tenant, () => tenant.ValidUpto = after, cancellationToken).ConfigureAwait(false);
        ValidityAdjusted(_logger, tenant.Id, before, after);
        return after;
    }

    public Task MigrateTenantAsync(AppTenantInfo tenant, CancellationToken cancellationToken)
        => InitializeAsync(tenant, static (initializer, ct) => initializer.MigrateAsync(ct), cancellationToken);

    public Task SeedTenantAsync(AppTenantInfo tenant, CancellationToken cancellationToken)
        => InitializeAsync(tenant, static (initializer, ct) => initializer.SeedAsync(ct), cancellationToken);

    private async Task InitializeAsync(AppTenantInfo tenant, Func<IDbInitializer, CancellationToken, Task> operation,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ct.ThrowIfCancellationRequested();
        var scope = _services.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var setter = scope.ServiceProvider.GetRequiredService<IMultiTenantContextSetter>();
        using var lease = TenantContextLease<AppTenantInfo>.Enter(setter, tenant);
        foreach (var initializer in scope.ServiceProvider.GetServices<IDbInitializer>())
        {
            ct.ThrowIfCancellationRequested();
            await operation(initializer, ct).ConfigureAwait(false);
        }
    }

    private SubscriptionWindow Observe(AppTenantInfo tenant)
        => SubscriptionWindow.Observe(_clock.GetUtcNow().UtcDateTime, tenant.ValidUpto, _billing.GracePeriodDays);

    private async Task<AppTenantInfo> RequireTenantAsync(string id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = await _store.GetAsync(id).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return tenant ?? throw new NotFoundException().Localized<MultitenancyResources>("Multitenancy.TenantNotFound", id);
    }

    private async Task UpdateAsync(AppTenantInfo tenant, Action edit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cache = TenantCache.Find(_services);
        if (cache is not null)
        {
            // If post-commit population fails, the previous grant must already be gone.
            await cache.RemoveAsync(tenant.Id).ConfigureAwait(false);
        }

        ct.ThrowIfCancellationRequested();
        var snapshot = (tenant.IsActive, tenant.ValidUpto, tenant.Plan);
        try
        {
            edit();
            if (!await _store.UpdateAsync(tenant).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The tenant could not be updated in the catalog.");
            }
        }
        catch
        {
            // A store may have returned the very instance currently in use.
            (tenant.IsActive, tenant.ValidUpto, tenant.Plan) = snapshot;
            throw;
        }

        await TenantCache.RefreshAsync(cache, tenant).ConfigureAwait(false);
    }

    [LoggerMessage(12002, LogLevel.Information,
        "Operator adjusted validity for tenant {TenantId} from {Before:O} to {After:O}")]
    private static partial void ValidityAdjusted(ILogger logger, string tenantId, DateTime before, DateTime after);
}
