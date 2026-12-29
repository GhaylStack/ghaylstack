using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Billing.Services;

public sealed class UsageReporter(
    BillingDbContext db,
    IQuotaService quotas,
    QuotaPlanResolver planResolver,
    IMultiTenantStore<AppTenantInfo> tenantStore,
    ILogger<UsageReporter> logger) : IUsageReporter
{
    private static readonly Action<ILogger, int, int, int, Exception?> Reported =
        LoggerMessage.Define<int, int, int>(LogLevel.Information, new EventId(1, nameof(UsageReporter)),
            "Returned {Count} usage snapshots for {Year}-{Month}");

    public async Task<IReadOnlyList<UsageSnapshot>> CaptureForPeriodAsync(
        string tenantId, int periodYear, int periodMonth, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = await tenantStore.GetAsync(tenantId);
        var period = db.UsageSnapshots.AsNoTracking().Where(row =>
            row.TenantId == tenantId && row.PeriodYear == periodYear && row.PeriodMonth == periodMonth);
        var snapshots = await period.ToDictionaryAsync(row => row.Resource, cancellationToken);
        var resources = Enum.GetValues<QuotaResource>();
        var pending = new List<UsageSnapshot>(resources.Length);
        foreach (var resource in resources)
        {
            if (snapshots.ContainsKey(resource))
            {
                continue;
            }

            var usage = await quotas.GetForPeriodAsync(tenantId, resource, periodYear, periodMonth, cancellationToken);
            var limit = planResolver.ResolveLimit(tenant, resource);
            var next = UsageSnapshot.Capture(
                tenantId, periodYear, periodMonth, resource, usage, limit < 0 ? long.MaxValue : limit);
            snapshots.Add(resource, next);
            pending.Add(next);
        }

        if (pending.Count != 0)
        {
            db.UsageSnapshots.AddRange(pending);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException failure) when (
                failure.Entries.Count > 0 &&
                failure.Entries.All(entry => entry.Entity is UsageSnapshot row && pending.Contains(row)))
            {
                // A concurrent worker may have won the period's unique keys.
                // Only acknowledge the complete, persisted set for this exact tenant and period.
                foreach (var row in pending)
                {
                    db.Entry(row).State = EntityState.Detached;
                }

                snapshots = await period.ToDictionaryAsync(row => row.Resource, cancellationToken);
                if (!resources.All(snapshots.ContainsKey))
                {
                    throw;
                }
            }
        }

        var result = Array.ConvertAll(resources, resource => snapshots[resource]);
        Reported(logger, result.Length, periodYear, periodMonth, null);
        return result;
    }
}
