using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Contracts.v1.Plans;
using GhaylStack.Modules.Billing.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Billing.Features.v1.Plans.GetPlans;

public sealed class GetPlansQueryHandler(BillingDbContext dbContext)
    : IQueryHandler<GetPlansQuery, IReadOnlyList<BillingPlanDto>>
{
    public async ValueTask<IReadOnlyList<BillingPlanDto>> Handle(GetPlansQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var visible = dbContext.Plans.AsNoTracking();
        if (!query.IncludeInactive)
        {
            visible = visible.Where(plan => plan.IsActive);
        }

        var plans = await visible.OrderBy(plan => plan.Key).ToListAsync(cancellationToken);
        return plans.ConvertAll(plan => new BillingPlanDto(
            plan.Id, plan.Key, plan.Name, plan.Currency, plan.MonthlyBasePrice.Amount, plan.OverageRates,
            plan.IsActive, plan.Interval, plan.AnnualPrice?.Amount));
    }
}
