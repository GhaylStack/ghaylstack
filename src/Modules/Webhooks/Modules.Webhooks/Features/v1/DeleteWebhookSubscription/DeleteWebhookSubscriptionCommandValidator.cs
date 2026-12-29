using FluentValidation;
using GhaylStack.Modules.Webhooks.Contracts.v1.DeleteWebhookSubscription;

namespace GhaylStack.Modules.Webhooks.Features.v1.DeleteWebhookSubscription;

public sealed class DeleteWebhookSubscriptionCommandValidator : AbstractValidator<DeleteWebhookSubscriptionCommand>
{
    public DeleteWebhookSubscriptionCommandValidator()
    {
        RuleFor(command => command.Id).NotEmpty();
    }
}
