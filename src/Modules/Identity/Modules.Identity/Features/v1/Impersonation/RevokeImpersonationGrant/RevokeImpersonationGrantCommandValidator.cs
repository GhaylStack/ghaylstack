using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.RevokeImpersonationGrant;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Impersonation.RevokeImpersonationGrant;

public sealed class RevokeImpersonationGrantCommandValidator : AbstractValidator<RevokeImpersonationGrantCommand>
{
    public RevokeImpersonationGrantCommandValidator() : this(null) { }

    public RevokeImpersonationGrantCommandValidator(IStringLocalizer<SharedResources>? localizer)
    {
        RuleFor(command => command.GrantId).NotEmpty();
        RuleFor(command => command.Reason)
            .MaximumLength(500)
            .WithMessage(_ => localizer is null
                ? "Validation.ReasonMaxLength"
                : localizer["Validation.ReasonMaxLength"].Value);
    }
}
