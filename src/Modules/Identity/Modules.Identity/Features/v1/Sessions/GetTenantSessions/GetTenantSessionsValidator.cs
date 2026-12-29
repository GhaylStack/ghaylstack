using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.GetTenantSessions;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.GetTenantSessions;

public sealed class GetTenantSessionsValidator : AbstractValidator<GetTenantSessionsQuery>
{
    public GetTenantSessionsValidator(IStringLocalizer<SharedResources> localizer)
    {
        RuleFor(sessions => sessions.PageNumber)
            .GreaterThanOrEqualTo(1)
            .WithMessage(_ => localizer["Validation.PageNumberMinimum"]);
        RuleFor(sessions => sessions.PageSize)
            .GreaterThanOrEqualTo(1)
            .WithMessage(_ => localizer["Validation.PageSizeMinimum"]);
    }
}
