using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Modules.Multitenancy.Contracts.Events;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Notifications.IntegrationEventHandlers;

public sealed class TenantNearingExpiryEmailHandler(
    IMailService mailService,
    ILogger<TenantNearingExpiryEmailHandler> logger) : IIntegrationEventHandler<TenantNearingExpiryIntegrationEvent>
{
    public Task HandleAsync(TenantNearingExpiryIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        var (subject, html, text) = BillingEmailBodies.NearingExpiry(
            @event.TenantName, @event.PlanKey, @event.ValidUpto, @event.DaysRemaining);
        return BillingEmailSender.SendAsync(
            mailService, logger, @event.AdminEmail, subject, html, text, "nearing-expiry", ct);
    }
}
