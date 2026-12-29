using System.Data.Common;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenantMigrations;
using GhaylStack.Modules.Multitenancy.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Modules.Multitenancy.Features.v1.GetTenantMigrations;

public sealed class GetTenantMigrationsQueryHandler(
    IMultiTenantStore<AppTenantInfo> tenantStore,
    IServiceScopeFactory scopeFactory)
    : IQueryHandler<GetTenantMigrationsQuery, IReadOnlyCollection<TenantMigrationStatusDto>>
{
    public async ValueTask<IReadOnlyCollection<TenantMigrationStatusDto>> Handle(
        GetTenantMigrationsQuery query,
        CancellationToken cancellationToken)
    {
        var results = new List<TenantMigrationStatusDto>();
        var tenants = await tenantStore.GetAllAsync().ConfigureAwait(false);
        foreach (var tenant in tenants)
        {
            results.Add(await InspectAsync(tenant, cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    private async Task<TenantMigrationStatusDto> InspectAsync(AppTenantInfo tenant, CancellationToken cancellationToken)
    {
        string? provider = null;
        string? lastApplied = null;
        string? error = null;
        string[] pending = [];
        try
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(tenant.Id);
            await using var scope = scopeFactory.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var setter = services.GetRequiredService<IMultiTenantContextSetter>();
            var previous = (setter as IMultiTenantContextAccessor)?.MultiTenantContext
                ?? services.GetService<IMultiTenantContextAccessor<AppTenantInfo>>()?.MultiTenantContext;
            try
            {
                setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
                cancellationToken.ThrowIfCancellationRequested();

                var database = services.GetRequiredService<TenantDbContext>().Database;
                provider = database.ProviderName;
                var applied = (await database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToArray();

                // Derive both fields from one history read, even if migrations are running elsewhere.
                pending = database.GetMigrations().Except(applied, StringComparer.OrdinalIgnoreCase).ToArray();
                lastApplied = applied.LastOrDefault();
            }
            finally
            {
                setter.MultiTenantContext = previous ?? new MultiTenantContext<AppTenantInfo>(null);
            }
        }
        catch (Exception failure)
        {
            // Providers may include connection material in their diagnostics.
            error = failure switch
            {
                OperationCanceledException => "Multitenancy.MigrationInspectionCanceled",
                TimeoutException => "Multitenancy.MigrationInspectionTimeout",
                DbException => "Multitenancy.MigrationStoreUnavailable",
                _ => "Multitenancy.MigrationInspectionFailed"
            };
        }

        return new TenantMigrationStatusDto
        {
            TenantId = tenant.Id!,
            Name = tenant.Name!,
            IsActive = tenant.IsActive,
            ValidUpto = tenant.ValidUpto,
            Provider = provider,
            LastAppliedMigration = lastApplied,
            PendingMigrations = pending,
            HasPendingMigrations = pending.Length != 0,
            Error = error
        };
    }
}
