using FluentValidation;

namespace GhaylStack.Modules.Billing.Features.v1.Wallets;

internal static class TopupRequestPaging
{
    private const int MaximumPageSize = 100;

    internal static void Apply<TQuery>(
        IRuleBuilderInitial<TQuery, int> pageNumber,
        IRuleBuilderInitial<TQuery, int> pageSize)
    {
        pageNumber.GreaterThan(0);
        pageSize.InclusiveBetween(1, MaximumPageSize);
    }
}
