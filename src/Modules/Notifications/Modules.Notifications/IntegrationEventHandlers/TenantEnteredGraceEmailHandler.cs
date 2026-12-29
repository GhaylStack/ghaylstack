using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Modules.Multitenancy.Contracts.Events;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Notifications.IntegrationEventHandlers;

public sealed class TenantEnteredGraceEmailHandler(
    IMailService mailService,
    ILogger<TenantEnteredGraceEmailHandler> logger) : IIntegrationEventHandler<TenantEnteredGraceIntegrationEvent>
{
    public Task HandleAsync(TenantEnteredGraceIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        var (subject, html, text) = BillingEmailBodies.EnteredGrace(
            @event.TenantName, @event.PlanKey, @event.ValidUpto, @event.GraceEndsUtc);
        return BillingEmailSender.SendAsync(
            mailService, logger, @event.AdminEmail, subject, html, text, "entered-grace", ct);
    }
}
