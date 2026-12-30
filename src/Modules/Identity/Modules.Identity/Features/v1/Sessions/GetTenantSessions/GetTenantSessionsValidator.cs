using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.GetTenantSessions;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.GetTenantSessions;

public sealed class GetTenantSessionsValidator : AbstractValidator<GetTenantSessionsQuery>
{
    public GetTenantSessionsValidator(IStringLocalizer<SharedResources> localizer)
    {
        // The session handler owns the fallback for large page sizes.
        IdentityPageRules.Apply(
            RuleFor(query => query.PageNumber),
            RuleFor(query => query.PageSize),
            static field => field.GreaterThanOrEqualTo(1),
            localizer);
    }
}
