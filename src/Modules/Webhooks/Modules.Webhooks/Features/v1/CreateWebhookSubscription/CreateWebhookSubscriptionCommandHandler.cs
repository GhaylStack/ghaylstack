using System.Security.Cryptography;
using GhaylStack.Modules.Webhooks.Contracts.v1.CreateWebhookSubscription;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Domain;
using GhaylStack.Modules.Webhooks.Services;
using Mediator;

namespace GhaylStack.Modules.Webhooks.Features.v1.CreateWebhookSubscription;

public sealed class CreateWebhookSubscriptionCommandHandler(
    WebhookDbContext dbContext,
    IWebhookSecretProtector secretProtector)
    : ICommandHandler<CreateWebhookSubscriptionCommand, Guid>
{
    public async ValueTask<Guid> Handle(
        CreateWebhookSubscriptionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        var protectedSecret = secretProtector.Protect(command.Secret);
        if (!string.IsNullOrEmpty(command.Secret) && string.IsNullOrEmpty(protectedSecret))
        {
            throw new CryptographicException("Could not protect the webhook signing secret.");
        }

        var subscription = WebhookSubscription.Create(command.Url, command.Events, protectedSecret);
        dbContext.Subscriptions.Add(subscription);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return subscription.Id;
    }
}
