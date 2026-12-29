using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Modules.Multitenancy.Contracts.Events;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Notifications.IntegrationEventHandlers;

public sealed class TenantExpiredEmailHandler(
    IMailService mailService,
    ILogger<TenantExpiredEmailHandler> logger) : IIntegrationEventHandler<TenantExpiredIntegrationEvent>
{
    public Task HandleAsync(TenantExpiredIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        var (subject, html, text) = BillingEmailBodies.Expired(
            @event.TenantName, @event.PlanKey, @event.ValidUpto);
        return BillingEmailSender.SendAsync(
            mailService, logger, @event.AdminEmail, subject, html, text, "expired", ct);
    }
}
