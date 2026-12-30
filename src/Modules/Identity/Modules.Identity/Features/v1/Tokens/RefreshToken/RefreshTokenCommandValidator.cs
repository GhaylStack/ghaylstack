using FluentValidation;
using GhaylStack.Modules.Identity.Contracts.v1.Tokens.RefreshToken;

namespace GhaylStack.Modules.Identity.Features.v1.Tokens.RefreshToken;

public sealed class RefreshTokenCommandValidator : AbstractValidator<RefreshTokenCommand>
{
    public RefreshTokenCommandValidator()
    {
        RuleFor(static command => command.RefreshToken).NotEmpty();
    }
}
