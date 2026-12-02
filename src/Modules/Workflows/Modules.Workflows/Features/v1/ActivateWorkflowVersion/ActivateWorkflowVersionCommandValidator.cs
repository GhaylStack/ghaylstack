using FluentValidation;
using GhaylStack.Modules.Workflows.Contracts.v1;

namespace GhaylStack.Modules.Workflows.Features.v1.ActivateWorkflowVersion;

public sealed class ActivateWorkflowVersionCommandValidator : AbstractValidator<ActivateWorkflowVersionCommand>
{
    public ActivateWorkflowVersionCommandValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
    }
}
