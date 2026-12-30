#nullable enable

using FluentValidation;
using GhaylStack.Framework.Web.Validation;
using GhaylStack.Modules.Billing.Contracts.v1.Subscriptions;

namespace GhaylStack.Modules.Billing.Features.v1.Subscriptions.AssignSubscription;

public sealed class AssignSubscriptionCommandValidator : AbstractValidator<AssignSubscriptionCommand>
{
    public AssignSubscriptionCommandValidator()
    {
        CommandFields.RequireText(this, static command => command.TenantId, maximumLength: 64);
        CommandFields.RequireText(this, static command => command.PlanKey, maximumLength: 64);
    }
}
