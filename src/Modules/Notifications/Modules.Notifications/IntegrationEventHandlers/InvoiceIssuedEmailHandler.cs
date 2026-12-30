using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.Events;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Notifications.IntegrationEventHandlers;

public sealed class InvoiceIssuedEmailHandler(
    IMultiTenantStore<AppTenantInfo> tenantStore,
    IMailService mailService,
    ILogger<InvoiceIssuedEmailHandler> logger) : IIntegrationEventHandler<InvoiceIssuedIntegrationEvent>
{
    public async Task HandleAsync(InvoiceIssuedIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        string? recipient = await FindAdministratorAsync(@event.TenantId);
        if (!string.IsNullOrWhiteSpace(recipient))
        {
            await SendInvoiceAsync(@event, recipient, ct);
        }
    }

    private async Task<string?> FindAdministratorAsync(string? tenantId)
    {
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            return null;
        }

        AppTenantInfo? tenant = await tenantStore.GetAsync(tenantId);
        return tenant?.AdminEmail;
    }

    private Task SendInvoiceAsync(InvoiceIssuedIntegrationEvent invoice, string recipient, CancellationToken ct)
    {
        // Rendering failures must reach the event dispatcher. The sender owns delivery diagnostics.
        var (subject, html, text) = BillingEmailBodies.InvoiceIssued(
            invoice.InvoiceNumber, invoice.Amount, invoice.Currency, invoice.DueAtUtc);

        return BillingEmailSender.SendAsync(mailService, logger, recipient, subject, html, text, "invoice-issued", ct);
    }
}
