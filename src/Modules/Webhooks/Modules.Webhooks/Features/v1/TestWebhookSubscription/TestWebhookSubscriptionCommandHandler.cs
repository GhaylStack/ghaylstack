using System.Text.Json;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Webhooks.Contracts.v1.TestWebhookSubscription;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Localization;
using GhaylStack.Modules.Webhooks.Services;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Webhooks.Features.v1.TestWebhookSubscription;

public sealed class TestWebhookSubscriptionCommandHandler(
    WebhookDbContext dbContext,
    IWebhookDeliveryService deliveryService,
    IWebhookSecretProtector secretProtector)
    : ICommandHandler<TestWebhookSubscriptionCommand, bool>
{
    public async ValueTask<bool> Handle(
        TestWebhookSubscriptionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        var subscription = await dbContext.Subscriptions.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == command.Id, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new NotFoundException($"Webhook subscription {command.Id:D} was not found.")
                .Localized<WebhooksResources>("Webhooks.SubscriptionNotFound", command.Id);

        const string eventType = "webhook.test";
        var payload = JsonSerializer.Serialize(new
        {
            eventType,
            timestamp = DateTime.UtcNow,
            message = "This is a test webhook delivery."
        });
        var secret = PersistedWebhookSecrets.Read(secretProtector, subscription.ProtectedSecret);
        await deliveryService.DeliverAsync(subscription.Id, subscription.Url, secret, eventType, payload, cancellationToken)
            .ConfigureAwait(false);

        // Remote acceptance has its own status in delivery history.
        return true;
    }
}
