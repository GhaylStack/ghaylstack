using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Contracts.v1.Plans;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Billing.Features.v1.Plans.GetPlans;

public sealed class GetPlansQueryHandler(BillingDbContext dbContext)
    : IQueryHandler<GetPlansQuery, IReadOnlyList<BillingPlanDto>>
{
    public async ValueTask<IReadOnlyList<BillingPlanDto>> Handle(
        GetPlansQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var catalog = dbContext.Plans.AsNoTracking();
        var visible = query.IncludeInactive ? catalog : catalog.Where(static plan => plan.IsActive);
        var ordered = visible.OrderBy(static plan => plan.Key).AsAsyncEnumerable();

        // Currency and the rate dictionary are domain views. Read them from each materialized plan.
        var summaries = new List<BillingPlanDto>();
        await foreach (var plan in ordered.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            summaries.Add(Summarize(plan));
        }

        return summaries;
    }

    private static BillingPlanDto Summarize(BillingPlan plan) =>
        new(
            Id: plan.Id,
            Key: plan.Key,
            Name: plan.Name,
            Currency: plan.Currency,
            MonthlyBasePrice: plan.MonthlyBasePrice.Amount,
            OverageRates: plan.OverageRates,
            IsActive: plan.IsActive,
            Interval: plan.Interval,
            AnnualPrice: plan.AnnualPrice?.Amount);
}
