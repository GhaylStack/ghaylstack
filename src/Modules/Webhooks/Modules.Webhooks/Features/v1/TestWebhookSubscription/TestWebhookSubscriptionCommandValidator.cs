using FluentValidation;
using GhaylStack.Modules.Webhooks.Contracts.v1.TestWebhookSubscription;

namespace GhaylStack.Modules.Webhooks.Features.v1.TestWebhookSubscription;

public sealed class TestWebhookSubscriptionCommandValidator : AbstractValidator<TestWebhookSubscriptionCommand>
{
    public TestWebhookSubscriptionCommandValidator()
    {
        RuleFor(command => command.Id).NotEmpty();
    }
}
