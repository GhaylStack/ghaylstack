using System.Data.Common;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Localization;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Multitenancy.Provisioning;

public sealed class TenantProvisioningJob(
    ITenantProvisioningService provisioningService,
    IMultiTenantStore<AppTenantInfo> tenantStore,
    IMultiTenantContextSetter tenantContextSetter,
    ITenantService tenantService,
    ILogger<TenantProvisioningJob> logger)
{
    private static readonly TenantProvisioningStepName[] Steps =
    [
        TenantProvisioningStepName.Database,
        TenantProvisioningStepName.Migrations,
        TenantProvisioningStepName.Seeding,
        TenantProvisioningStepName.CacheWarm
    ];

    private static readonly Action<ILogger, string, string, TenantProvisioningStepName, string, Exception?> LogFailure =
        LoggerMessage.Define<string, string, TenantProvisioningStepName, string>(
            LogLevel.Error, new EventId(1, nameof(LogFailure)),
            "Provisioning {TenantId} ({CorrelationId}) failed at {Step} with {Category}");

    private static readonly Action<ILogger, string, string, TenantProvisioningStepName, Exception?> LogReportFailure =
        LoggerMessage.Define<string, string, TenantProvisioningStepName>(
            LogLevel.Error, new EventId(2, nameof(LogReportFailure)),
            "Could not record provisioning failure for {TenantId} ({CorrelationId}) at {Step}");

    private static readonly Action<ILogger, string, string, Exception?> LogCompletion =
        LoggerMessage.Define<string, string>(
            LogLevel.Information, new EventId(3, nameof(LogCompletion)),
            "Provisioned tenant {TenantId} ({CorrelationId})");

    public async Task RunAsync(string tenantId, string correlationId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);
        AppTenantInfo? tenant;
        try
        {
            tenant = await tenantStore.GetAsync(tenantId).ConfigureAwait(false);
        }
        catch (OperationCanceledException canceled)
        {
            throw new OperationCanceledException("Multitenancy.ProvisioningCanceled", canceled.CancellationToken);
        }
        catch (Exception)
        {
            throw new InvalidOperationException("Multitenancy.ProvisioningStoreUnavailable");
        }

        if (tenant is null || !string.Equals(tenant.Id, tenantId, StringComparison.Ordinal))
        {
            throw new NotFoundException($"Tenant {tenantId} not found during provisioning.")
                .Localized<MultitenancyResources>("Multitenancy.TenantNotFoundDuringProvisioning", tenantId);
        }

        var previous = (tenantContextSetter as IMultiTenantContextAccessor)?.MultiTenantContext;
        var current = TenantProvisioningStepName.Database;
        try
        {
            // A resumed job can skip its first checkpoint yet still needs an isolated context.
            tenantContextSetter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            foreach (var step in Steps)
            {
                current = step;
                cancellationToken.ThrowIfCancellationRequested();
                if (!await provisioningService.MarkRunningAsync(
                    tenantId, correlationId, step, cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                cancellationToken.ThrowIfCancellationRequested();
                switch (step)
                {
                    case TenantProvisioningStepName.Migrations:
                        await tenantService.MigrateTenantAsync(tenant, cancellationToken).ConfigureAwait(false);
                        break;
                    case TenantProvisioningStepName.Seeding:
                        await tenantService.SeedTenantAsync(tenant, cancellationToken).ConfigureAwait(false);
                        break;
                }

                await provisioningService.MarkStepCompletedAsync(
                    tenantId, correlationId, step, cancellationToken).ConfigureAwait(false);
            }

            await provisioningService.MarkCompletedAsync(tenantId, correlationId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            var category = failure switch
            {
                OperationCanceledException => "Multitenancy.ProvisioningCanceled",
                TimeoutException => "Multitenancy.ProvisioningTimeout",
                DbException => "Multitenancy.ProvisioningStoreUnavailable",
                _ => "Multitenancy.ProvisioningFailed"
            };
            LogFailure(logger, tenantId, correlationId, current, category, null);

            try
            {
                await provisioningService.MarkFailedAsync(
                    tenantId, correlationId, current, category, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A canceled or unavailable reporter must not replace the underlying failure.
                LogReportFailure(logger, tenantId, correlationId, current, null);
            }

            // The runner can persist exception details. Keep provider diagnostics out of job state.
            if (failure is OperationCanceledException canceled)
            {
                throw new OperationCanceledException(category, canceled.CancellationToken);
            }

            throw new InvalidOperationException(category);
        }
        finally
        {
            tenantContextSetter.MultiTenantContext = previous ?? new MultiTenantContext<AppTenantInfo>(null);
        }

        LogCompletion(logger, tenantId, correlationId, null);
    }
}
