using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Auditing.Persistence;

public sealed class AuditRetentionJob(
    IServiceScopeFactory scopeFactory,
    AuditRetentionOptions opts,
    TimeProvider timeProvider,
    ILogger<AuditRetentionJob> logger)
{
    private static readonly Action<ILogger, int, Exception?> LogIncompleteTenant = LoggerMessage.Define<int>(
        LogLevel.Error,
        new EventId(1, nameof(LogIncompleteTenant)),
        "Audit retention failed for tenant entry {Ordinal}. The run requires a retry.");

    public async Task RunAsync(CancellationToken ct)
    {
        if (!opts.Enabled)
        {
            return;
        }

        ct.ThrowIfCancellationRequested();
        var tenants = await ReadTenantsAsync(ct).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        // Validate the entire policy before deleting the first row. A missing
        // category must never implicitly mean that its retention period is zero.
        var policy = new (AuditEventType Type, DateTime Cutoff)[]
        {
            (AuditEventType.Activity, Cutoff(now, opts.ActivityRetentionDays)),
            (AuditEventType.EntityChange, Cutoff(now, opts.EntityChangeRetentionDays)),
            (AuditEventType.Security, Cutoff(now, opts.SecurityRetentionDays)),
            (AuditEventType.Exception, Cutoff(now, opts.ExceptionRetentionDays))
        };
        ArgumentOutOfRangeException.ThrowIfNegative(opts.DeleteBatchSize);
        var batchSize = Math.Max(100, opts.DeleteBatchSize);
        var incomplete = false;
        for (var index = 0; index < tenants.Count; index++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await PruneTenantAsync(tenants[index], policy, batchSize, ct).ConfigureAwait(false);
            }
            catch (Exception failure) when (failure is not OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
                // Provider failures can include sensitive connection and row data.
                LogIncompleteTenant(logger, index + 1, null);
                incomplete = true;
            }
        }

        ct.ThrowIfCancellationRequested();
        if (incomplete)
        {
            throw new InvalidOperationException("Audit retention is incomplete. Retry the remaining work.");
        }
    }

    private static DateTime Cutoff(DateTime now, int days)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(days);
        return now.AddDays(-days);
    }

    private async Task<IReadOnlyList<AppTenantInfo>> ReadTenantsAsync(CancellationToken ct)
    {
        try
        {
            var scope = scopeFactory.CreateAsyncScope();
            await using var lifetime = scope.ConfigureAwait(false);
            var store = scope.ServiceProvider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
            var descriptors = await store.GetAllAsync().WaitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return TenantEnumeration.MaterializeTenants(descriptors);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            throw new InvalidOperationException("The audit retention tenant list is unavailable.");
        }
    }

    private async Task PruneTenantAsync(
        AppTenantInfo tenant,
        (AuditEventType Type, DateTime Cutoff)[] policy,
        int batchSize,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenant.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenant.Identifier);
        var scope = scopeFactory.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var services = scope.ServiceProvider;
        var accessor = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        var prior = accessor.MultiTenantContext;
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            RequireTenant(tenant.Id, accessor.MultiTenantContext.TenantInfo);
            var database = services.GetRequiredService<AuditDbContext>();
            foreach (var (type, cutoff) in policy)
            {
                var eligible = database.AuditRecords.Where(row =>
                    row.TenantId == tenant.Id && row.EventType == (int)type && row.OccurredAtUtc < cutoff &&
                    (row.Tags & (long)AuditTag.RetainedLong) == 0);
                var oldest = eligible.OrderBy(row => row.OccurredAtUtc)
                    .ThenBy(row => row.Id)
                    .Take(batchSize)
                    .Select(row => row.Id);

                int affected;
                do
                {
                    ct.ThrowIfCancellationRequested();
                    RequireTenant(tenant.Id, accessor.MultiTenantContext.TenantInfo);
                    RequireTenant(tenant.Id, database.TenantInfo);

                    // Keep the authorization and cutoff predicates on the delete
                    // as well as on the bounded subquery. Only row IDs are selected.
                    affected = await eligible.Where(row => oldest.Contains(row.Id))
                        .ExecuteDeleteAsync(ct).ConfigureAwait(false);
                }
                while (affected == batchSize);
            }
        }
        finally
        {
            setter.MultiTenantContext = prior;
        }
    }

    private static void RequireTenant(string expected, ITenantInfo? bound)
    {
        if (!string.Equals(expected, bound?.Id, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Audit retention requires a matching tenant scope.");
        }
    }
}
