using FluentValidation;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.GetTopupRequests;

public sealed class GetTopupRequestsQueryValidator : AbstractValidator<GetTopupRequestsQuery>
{
    public GetTopupRequestsQueryValidator()
    {
        RuleFor(static query => query.PageNumber).GreaterThan(0);
        RuleFor(static query => query.PageSize).InclusiveBetween(1, 100);
    }
}
