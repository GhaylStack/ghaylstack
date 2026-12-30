using System;
using FluentValidation;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookSubscriptions;

namespace GhaylStack.Modules.Webhooks.Features.v1.GetWebhookSubscriptions
{
    public sealed class GetWebhookSubscriptionsQueryValidator : AbstractValidator<GetWebhookSubscriptionsQuery>
    {
        public GetWebhookSubscriptionsQueryValidator() =>
            WebhookRequestRules.LimitPage(
                RuleFor(query => query.PageNumber),
                RuleFor(query => query.PageSize));
    }
}

namespace GhaylStack.Modules.Webhooks.Features.v1
{
    internal static class WebhookRequestRules
    {
        internal static void RequireSubscription<TRequest>(IRuleBuilder<TRequest, Guid> identifier) =>
            identifier.NotEmpty();

        internal static void LimitPage<TQuery>(
            IRuleBuilder<TQuery, int> pageNumber,
            IRuleBuilder<TQuery, int> pageSize)
        {
            pageNumber.GreaterThan(0);
            pageSize.InclusiveBetween(1, 100);
        }
    }
}
