using FluentValidation;
using GhaylStack.Modules.Billing.Contracts.v1.Subscriptions;

namespace GhaylStack.Modules.Billing.Features.v1.Subscriptions.AssignSubscription;

public sealed class AssignSubscriptionCommandValidator : AbstractValidator<AssignSubscriptionCommand>
{
    public AssignSubscriptionCommandValidator()
    {
        RequireKey(RuleFor(command => command.TenantId));
        RequireKey(RuleFor(command => command.PlanKey));
    }

    private static void RequireKey(IRuleBuilder<AssignSubscriptionCommand, string> rule)
    {
        rule.NotEmpty().MaximumLength(64);
    }
}
