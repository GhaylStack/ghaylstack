using FluentValidation;
using GhaylStack.Modules.Auditing.Contracts.v1.GetSecurityAudits;
using GhaylStack.Modules.Auditing.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Auditing.Features.v1.GetSecurityAudits;

public sealed class GetSecurityAuditsQueryValidator : AbstractValidator<GetSecurityAuditsQuery>
{
    public GetSecurityAuditsQueryValidator(IStringLocalizer<AuditingResources> localizer)
    {
        this.CheckPeriod(localizer, static events => (events.FromUtc, events.ToUtc));
    }
}
