using System.Linq.Expressions;
using FluentValidation;
using GhaylStack.Modules.Billing.Contracts;

namespace GhaylStack.Modules.Billing.Features.v1.Plans;

internal static class PlanRules
{
    internal static void RequirePlanName<T>(this IRuleBuilderInitial<T, string> name) =>
        name.NotEmpty().MaximumLength(128);

    internal static void CheckPricing<T>(
        this AbstractValidator<T> plan,
        Expression<Func<T, decimal>> monthly,
        Expression<Func<T, PlanInterval>> interval,
        Expression<Func<T, decimal?>> annual)
    {
        plan.RuleFor(monthly).GreaterThanOrEqualTo(decimal.Zero);
        plan.RuleFor(interval).IsInEnum();
        // FluentValidation compares a nullable price only when it has a value.
        plan.RuleFor(annual).GreaterThanOrEqualTo(decimal.Zero);
    }
}
