using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Services;
using GhaylStack.Modules.Multitenancy.Contracts.Events;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Billing.IntegrationEventHandlers;

public sealed class TenantSubscribedIntegrationEventHandler(
    BillingDbContext db,
    IBillingService billing,
    ILogger<TenantSubscribedIntegrationEventHandler> logger)
    : IIntegrationEventHandler<TenantSubscribedIntegrationEvent>
{
    private static readonly Action<ILogger, DateTime, Exception?> Subscribed =
        LoggerMessage.Define<DateTime>(LogLevel.Information, new EventId(1, nameof(TenantSubscribedIntegrationEvent)),
            "Processed subscription through {PeriodEndUtc}");

    public async Task HandleAsync(TenantSubscribedIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        var tenant = @event.TenantId;
        if (string.IsNullOrWhiteSpace(tenant))
        {
            throw new InvalidOperationException("TenantSubscribedIntegrationEvent is missing TenantId.");
        }

        await TenantSubscriptionMaintenance.ReplaceActiveSubscriptionAsync(
            db, tenant, @event.PlanId, @event.PeriodStartUtc, @event.PeriodEndUtc, ct);
        await billing.CreateSubscriptionInvoiceAsync(
            tenant, @event.PlanId, @event.PeriodStartUtc, @event.PeriodEndUtc, ct);
        Subscribed(logger, @event.PeriodEndUtc, null);
    }
}
