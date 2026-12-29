using FluentValidation;
using GhaylStack.Modules.Identity.Contracts.v1.Tokens.TokenGeneration;

namespace GhaylStack.Modules.Identity.Features.v1.Tokens.TokenGeneration;

public sealed class GenerateTokenCommandValidator : AbstractValidator<GenerateTokenCommand>
{
    public GenerateTokenCommandValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;
        RuleFor(credentials => credentials.Email).NotEmpty().EmailAddress();
        RuleFor(credentials => credentials.Password).NotEmpty();
    }
}
