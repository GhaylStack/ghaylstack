using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.RevokeSession;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.RevokeSession;

public sealed class RevokeSessionCommandValidator : AbstractValidator<RevokeSessionCommand>
{
    public RevokeSessionCommandValidator(IStringLocalizer<SharedResources> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(static command => command.SessionId)
            .NotEmpty()
            .WithMessage(_ => localizer["Validation.SessionIdRequired"]);
    }
}
