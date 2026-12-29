using Mediator;

namespace GhaylStack.Modules.Webhooks.Contracts.v1.DeleteWebhookSubscription;

public sealed record DeleteWebhookSubscriptionCommand(Guid Id)
    : ICommand;
