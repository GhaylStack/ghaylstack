using FluentValidation;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAuditSummary;
using GhaylStack.Modules.Auditing.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Auditing.Features.v1.GetAuditSummary;

public sealed class GetAuditSummaryQueryValidator : AbstractValidator<GetAuditSummaryQuery>
{
    public GetAuditSummaryQueryValidator(IStringLocalizer<AuditingResources> localizer)
    {
        this.CheckPeriod(
            localizer,
            static summary => (summary.FromUtc, summary.ToUtc),
            "Validation.SummaryWindowExceeded");
    }
}
