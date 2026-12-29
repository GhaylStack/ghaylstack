using FluentValidation;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookSubscriptions;

namespace GhaylStack.Modules.Webhooks.Features.v1.GetWebhookSubscriptions;

public sealed class GetWebhookSubscriptionsQueryValidator : AbstractValidator<GetWebhookSubscriptionsQuery>
{
    public GetWebhookSubscriptionsQueryValidator()
    {
        RuleFor(query => query.PageNumber).GreaterThan(0);
        RuleFor(query => query.PageSize).InclusiveBetween(1, 100);
    }
}
