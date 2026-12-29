using FluentValidation;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookDeliveries;

namespace GhaylStack.Modules.Webhooks.Features.v1.GetWebhookDeliveries;

public sealed class GetWebhookDeliveriesQueryValidator : AbstractValidator<GetWebhookDeliveriesQuery>
{
    public GetWebhookDeliveriesQueryValidator()
    {
        RuleFor(query => query.SubscriptionId).NotEmpty();
        RuleFor(query => query.PageNumber).GreaterThan(0);
        RuleFor(query => query.PageSize).InclusiveBetween(1, 100);
    }
}
