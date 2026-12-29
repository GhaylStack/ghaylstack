using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Webhooks.Services;

public sealed partial class WebhookFanoutHandler<TEvent>(
    WebhookDbContext db,
    IWebhookDispatcher dispatcher,
    IEventSerializer serializer,
    IMultiTenantContextAccessor<AppTenantInfo> tenantContextAccessor,
    ILogger<WebhookFanoutHandler<TEvent>> logger) : IIntegrationEventHandler<TEvent>
    where TEvent : IIntegrationEvent
{
    public async Task HandleAsync(TEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        ct.ThrowIfCancellationRequested();
        var tenantId = @event.TenantId;
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            return;
        }

        // IEventTenantScope resolves the catalog entry before constructing the handler.
        // Never retarget this already-bound DbContext or replace its ambient tenant.
        var current = tenantContextAccessor.MultiTenantContext.TenantInfo;
        if (!string.Equals(current?.Id, tenantId, StringComparison.Ordinal)
            || !string.Equals(db.TenantInfo?.Id, tenantId, StringComparison.Ordinal))
        {
            WrongScope(logger, @event.Id);
            return;
        }

        var eventType = typeof(TEvent).Name;
        var active = db.Subscriptions.AsNoTracking()
            .Where(row => row.IsActive)
            .Select(row => new { row.Id, row.EventsCsv });

        string? payload = null;
        await foreach (var target in active.AsAsyncEnumerable().WithCancellation(ct).ConfigureAwait(false))
        {
            if (!WebhookSubscription.Accepts(target.EventsCsv, eventType))
            {
                continue;
            }

            ct.ThrowIfCancellationRequested();
            payload ??= serializer.Serialize(@event);
            await TryEnqueueAsync(tenantId, target.Id, eventType, payload, ct).ConfigureAwait(false);
        }
    }

    private async Task TryEnqueueAsync(
        string tenantId, Guid subscriptionId, string eventType, string payload, CancellationToken ct)
    {
        try
        {
            await dispatcher.EnqueueAsync(tenantId, subscriptionId, eventType, payload, ct).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            // A broken queue entry must not suppress delivery to the remaining subscriptions.
            EnqueueFailed(logger, subscriptionId);
        }
    }

    [LoggerMessage(3, LogLevel.Warning, "Skipping webhook fanout for event {EventId} outside its database scope.")]
    private static partial void WrongScope(ILogger logger, Guid eventId);

    [LoggerMessage(4, LogLevel.Error, "Webhook enqueue failed for subscription {SubscriptionId}.")]
    private static partial void EnqueueFailed(ILogger logger, Guid subscriptionId);
}
