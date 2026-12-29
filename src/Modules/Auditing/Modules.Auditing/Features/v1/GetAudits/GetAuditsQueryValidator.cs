using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Web.Validation;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAudits;
using GhaylStack.Modules.Auditing.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Auditing.Features.v1.GetAudits;

public sealed class GetAuditsQueryValidator : AbstractValidator<GetAuditsQuery>
{
    public GetAuditsQueryValidator(
        IStringLocalizer<SharedResources> localizer,
        IStringLocalizer<AuditingResources> auditLocalizer)
    {
        Include(new PagedQueryValidator<GetAuditsQuery>(localizer));
        this.CheckPeriod(
            auditLocalizer,
            static audits => (audits.FromUtc, audits.ToUtc),
            "Validation.WindowExceeded");
    }
}
