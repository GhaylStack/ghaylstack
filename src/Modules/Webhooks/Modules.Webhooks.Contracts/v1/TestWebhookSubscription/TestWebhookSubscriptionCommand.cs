using Mediator;

namespace GhaylStack.Modules.Webhooks.Contracts.v1.TestWebhookSubscription;

public sealed record TestWebhookSubscriptionCommand(Guid Id)
    : ICommand<bool>;
