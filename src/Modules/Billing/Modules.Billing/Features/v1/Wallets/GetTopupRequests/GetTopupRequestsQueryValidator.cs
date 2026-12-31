using FluentValidation;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.GetTopupRequests;

public sealed class GetTopupRequestsQueryValidator : AbstractValidator<GetTopupRequestsQuery>
{
    public GetTopupRequestsQueryValidator()
    {
        TopupRequestPaging.Apply(
            RuleFor(query => query.PageNumber),
            RuleFor(query => query.PageSize));
    }
}
