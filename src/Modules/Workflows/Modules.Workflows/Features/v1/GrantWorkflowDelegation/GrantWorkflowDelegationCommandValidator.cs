using FluentValidation;
using GhaylStack.Modules.Workflows.Contracts.v1;
using P = GhaylStack.Modules.Workflows.Contracts.WorkflowPermissions;

namespace GhaylStack.Modules.Workflows.Features.v1.GrantWorkflowDelegation;

public sealed class GrantWorkflowDelegationCommandValidator : AbstractValidator<GrantWorkflowDelegationCommand>
{
    public GrantWorkflowDelegationCommandValidator()
    {
        RuleFor(x => x.UnitId).NotEmpty();
        RuleFor(x => x.DelegateId).NotEmpty();
        RuleFor(x => x.Permission).Equal(P.Approve);
        RuleFor(x => x.StartsAt).NotEmpty();
        RuleFor(x => x.EndsAt).GreaterThan(x => x.StartsAt);
    }
}
