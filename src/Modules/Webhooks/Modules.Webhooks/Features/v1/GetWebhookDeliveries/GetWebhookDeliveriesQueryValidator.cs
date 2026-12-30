using FluentValidation;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookDeliveries;

namespace GhaylStack.Modules.Webhooks.Features.v1.GetWebhookDeliveries;

public sealed class GetWebhookDeliveriesQueryValidator : AbstractValidator<GetWebhookDeliveriesQuery>
{
    public GetWebhookDeliveriesQueryValidator()
    {
        WebhookRequestRules.RequireSubscription(RuleFor(query => query.SubscriptionId));
        WebhookRequestRules.LimitPage(
            RuleFor(query => query.PageNumber),
            RuleFor(query => query.PageSize));
    }
}
