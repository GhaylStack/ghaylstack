using FluentValidation;
using GhaylStack.Modules.Billing.Contracts.v1.Subscriptions;

namespace GhaylStack.Modules.Billing.Features.v1.Subscriptions.AssignSubscription;

public sealed class AssignSubscriptionCommandValidator : AbstractValidator<AssignSubscriptionCommand>
{
    public AssignSubscriptionCommandValidator()
    {
        RuleFor(static command => command.TenantId)
            .NotEmpty()
            .MaximumLength(64);
        RuleFor(static command => command.PlanKey)
            .NotEmpty()
            .MaximumLength(64);
    }
}
