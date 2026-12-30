using System;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Webhooks.Contracts.v1.DeleteWebhookSubscription;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Webhooks.Features.v1.DeleteWebhookSubscription;

public sealed class DeleteWebhookSubscriptionCommandHandler(WebhookDbContext dbContext)
    : ICommandHandler<DeleteWebhookSubscriptionCommand>
{
    public async ValueTask<Unit> Handle(
        DeleteWebhookSubscriptionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        var subscription = await dbContext.Subscriptions
            .AsTracking()
            .SingleOrDefaultAsync(item => item.Id == command.Id, cancellationToken)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        if (subscription is null)
        {
            throw new NotFoundException($"Webhook subscription {command.Id:D} was not found.")
                .Localized<WebhooksResources>("Webhooks.SubscriptionNotFound", command.Id);
        }

        dbContext.Subscriptions.Remove(subscription);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
