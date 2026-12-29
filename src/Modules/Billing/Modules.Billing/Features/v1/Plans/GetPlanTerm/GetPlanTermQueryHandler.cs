using GhaylStack.Modules.Billing.Contracts.v1.Plans;
using GhaylStack.Modules.Billing.Data;
using Mediator;

namespace GhaylStack.Modules.Billing.Features.v1.Plans.GetPlanTerm;

public sealed class GetPlanTermQueryHandler(BillingDbContext dbContext)
    : IQueryHandler<GetPlanTermQuery, PlanTermResponse>
{
    public async ValueTask<PlanTermResponse> Handle(GetPlanTermQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var plan = await ActivePlan.RequireAsync(dbContext, query.PlanKey, cancellationToken);
        return new PlanTermResponse(plan.Id, plan.Key, plan.Name, plan.Interval,
            plan.TermMonths, plan.TermPrice.Amount, plan.Currency);
    }
}
