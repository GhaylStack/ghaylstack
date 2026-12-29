using FluentValidation;
using GhaylStack.Modules.Billing.Contracts.v1.Plans;

namespace GhaylStack.Modules.Billing.Features.v1.Plans.CreatePlan;

public sealed class CreatePlanCommandValidator : AbstractValidator<CreatePlanCommand>
{
    public CreatePlanCommandValidator()
    {
        RuleFor(plan => plan.Key).NotEmpty().MaximumLength(64);
        RuleFor(plan => plan.Name).RequirePlanName();
        RuleFor(plan => plan.Currency).NotEmpty().Length(3);

        this.CheckPricing(
            plan => plan.MonthlyBasePrice,
            plan => plan.Interval,
            plan => plan.AnnualPrice);
    }
}
