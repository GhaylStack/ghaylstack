using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.Events;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Multitenancy.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Multitenancy.Services;

public sealed partial class TenantExpiryScanJob(
    IMultiTenantStore<AppTenantInfo> tenantStore,
    TenantDbContext db,
    IOutboxWriter outbox,
    IMultiTenantContextSetter tenantContextSetter,
    TimeProvider timeProvider,
    IOptions<TenantBillingOptions> options,
    ILogger<TenantExpiryScanJob> logger)
{
    private const string Source = "Multitenancy";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var settings = options.Value;
        var tenants = await tenantStore.GetAllAsync().ConfigureAwait(false);
        foreach (var tenant in tenants)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!tenant.IsActive || string.Equals(tenant.Id, MultitenancyConstants.Root.Id, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var window = SubscriptionWindow.Observe(now, tenant.ValidUpto, settings.GracePeriodDays);
            var notice = SelectNotice(window, settings.ExpiryNotificationLeadDays);
            if (notice is null)
            {
                continue;
            }

            try
            {
                using var lease = TenantContextLease<AppTenantInfo>.Enter(tenantContextSetter, tenant);
                await DispatchAsync(tenant, window, notice, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                DeliveryFailed(logger, notice, tenant.Id, error.GetType().Name);
            }
        }
    }

    private static string? SelectNotice(SubscriptionWindow window, int leadDays)
        => window.State switch
        {
            SubscriptionWindow.Expired => TenantExpiryNoticeTypes.Expired,
            SubscriptionWindow.InGrace => TenantExpiryNoticeTypes.EnteredGrace,
            _ when window.DaysUntilExpiry <= Math.Max(0, leadDays) => TenantExpiryNoticeTypes.NearingExpiry,
            _ => null
        };

    private async Task DispatchAsync(AppTenantInfo tenant, SubscriptionWindow window, string type, CancellationToken ct)
    {
        var validity = window.ValidUpto;
        var message = CreateEvent(tenant, window, type);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            var exists = await db.TenantExpiryNotices.AsNoTracking()
                .AnyAsync(n => n.TenantId == tenant.Id && n.NoticeType == type && n.ValidUptoUtc == validity, token)
                .ConfigureAwait(false);
            if (exists)
            {
                return;
            }

            var marker = TenantExpiryNotice.Record(tenant.Id, type, validity, window.Now);
            try
            {
                if (db.Database.IsRelational())
                {
                    // Reserve the unique ledger row until the durable writer
                    // acknowledges delivery. An exception rolls the row back.
                    var transaction = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
                    await using var transactionLifetime = transaction.ConfigureAwait(false);
                    db.TenantExpiryNotices.Add(marker);
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    await outbox.AddAsync(message, token).ConfigureAwait(false);
                    await transaction.CommitAsync(token).ConfigureAwait(false);
                }
                else
                {
                    // A provider without rollback must never commit a marker
                    // for an event that the outbox has not accepted.
                    await outbox.AddAsync(message, token).ConfigureAwait(false);
                    db.TenantExpiryNotices.Add(marker);
                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                }
            }
            finally
            {
                db.Entry(marker).State = EntityState.Detached;
            }
        }, ct).ConfigureAwait(false);
    }

    private static IIntegrationEvent CreateEvent(AppTenantInfo tenant, SubscriptionWindow window, string type)
    {
        // The catalog and outbox may commit independently. Reusing the event
        // ID across attempts lets the inbox recognize redelivery after a crash.
        var identity = string.Create(CultureInfo.InvariantCulture, $"tenant-expiry/{type}/{window.ValidUpto.Ticks}/{tenant.Id}");
        var id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(identity)).AsSpan(0, 16));
        var correlation = id.ToString("N");
        var name = string.IsNullOrWhiteSpace(tenant.Name) ? tenant.Id : tenant.Name;
        return type switch
        {
            TenantExpiryNoticeTypes.NearingExpiry => new TenantNearingExpiryIntegrationEvent(
                id, window.Now, tenant.Id, correlation, Source, name, tenant.AdminEmail, tenant.Plan,
                window.ValidUpto, window.GraceEndsUtc, window.DaysUntilExpiry),
            TenantExpiryNoticeTypes.EnteredGrace => new TenantEnteredGraceIntegrationEvent(
                id, window.Now, tenant.Id, correlation, Source, name, tenant.AdminEmail, tenant.Plan,
                window.ValidUpto, window.GraceEndsUtc),
            TenantExpiryNoticeTypes.Expired => new TenantExpiredIntegrationEvent(
                id, window.Now, tenant.Id, correlation, Source, name, tenant.AdminEmail, tenant.Plan,
                window.ValidUpto, window.GraceEndsUtc),
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
    }

    [LoggerMessage(12003, LogLevel.Error,
        "Expiry notice {NoticeType} for tenant {TenantId} could not be recorded ({ErrorType})")]
    private static partial void DeliveryFailed(ILogger logger, string noticeType, string tenantId, string errorType);
}
