using FluentValidation;
using GhaylStack.Modules.Identity.Contracts.v1.Tokens.TokenGeneration;

namespace GhaylStack.Modules.Identity.Features.v1.Tokens.TokenGeneration;

public sealed class GenerateTokenCommandValidator : AbstractValidator<GenerateTokenCommand>
{
    public GenerateTokenCommandValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;

        RequiredEmailPolicy.Apply(RuleFor(command => command.Email));
        RuleFor(command => command.Password).NotEmpty();
    }
}
