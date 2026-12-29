using FluentValidation;
using GhaylStack.Modules.Billing.Contracts.v1.Plans;

namespace GhaylStack.Modules.Billing.Features.v1.Plans.UpdatePlan;

public sealed class UpdatePlanCommandValidator : AbstractValidator<UpdatePlanCommand>
{
    public UpdatePlanCommandValidator()
    {
        RuleFor(change => change.PlanId).NotEmpty();
        RuleFor(change => change.Name).RequirePlanName();

        this.CheckPricing(
            change => change.MonthlyBasePrice,
            change => change.Interval,
            change => change.AnnualPrice);
    }
}
