using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.AdminRevokeAllSessions;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.AdminRevokeAllSessions;

public sealed class AdminRevokeAllSessionsCommandValidator : AbstractValidator<AdminRevokeAllSessionsCommand>
{
    public AdminRevokeAllSessionsCommandValidator(IStringLocalizer<SharedResources> localizer)
    {
        RuleFor(revocation => revocation.UserId).RequireUserId(localizer);
        RuleFor(revocation => revocation.Reason).LimitRevocationReason(localizer);
    }
}
