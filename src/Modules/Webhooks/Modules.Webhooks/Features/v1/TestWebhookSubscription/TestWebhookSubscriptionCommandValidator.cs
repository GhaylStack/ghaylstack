using FluentValidation;
using GhaylStack.Modules.Webhooks.Contracts.v1.TestWebhookSubscription;

namespace GhaylStack.Modules.Webhooks.Features.v1.TestWebhookSubscription;

public sealed class TestWebhookSubscriptionCommandValidator : AbstractValidator<TestWebhookSubscriptionCommand>
{
    public TestWebhookSubscriptionCommandValidator() =>
        WebhookRequestRules.RequireSubscription(RuleFor(command => command.Id));
}
