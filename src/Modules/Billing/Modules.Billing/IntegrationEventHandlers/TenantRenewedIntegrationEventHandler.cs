using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Services;
using GhaylStack.Modules.Multitenancy.Contracts.Events;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Billing.IntegrationEventHandlers;

public sealed class TenantRenewedIntegrationEventHandler(
    BillingDbContext db,
    IBillingService billing,
    ILogger<TenantRenewedIntegrationEventHandler> logger)
    : IIntegrationEventHandler<TenantRenewedIntegrationEvent>
{
    private static readonly Action<ILogger, DateTime, bool, Exception?> Renewed =
        LoggerMessage.Define<DateTime, bool>(LogLevel.Information, new EventId(1, nameof(TenantRenewedIntegrationEvent)),
            "Processed renewal through {PeriodEndUtc} with plan change {PlanChanged}");

    public async Task HandleAsync(TenantRenewedIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        var tenant = @event.TenantId;
        if (string.IsNullOrWhiteSpace(tenant))
        {
            throw new InvalidOperationException("TenantRenewedIntegrationEvent is missing TenantId.");
        }

        if (@event.PlanChanged)
        {
            await TenantSubscriptionMaintenance.ReplaceActiveSubscriptionAsync(
                db, tenant, @event.PlanId, @event.PeriodStartUtc, @event.PeriodEndUtc, ct);
        }
        else
        {
            await TenantSubscriptionMaintenance.ExtendActiveSubscriptionAsync(db, tenant, @event.PeriodEndUtc, ct);
        }

        await billing.CreateSubscriptionInvoiceAsync(
            tenant, @event.PlanId, @event.PeriodStartUtc, @event.PeriodEndUtc, ct);
        Renewed(logger, @event.PeriodEndUtc, @event.PlanChanged, null);
    }
}
