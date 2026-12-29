using FluentValidation;
using GhaylStack.Modules.Auditing.Contracts.v1.GetExceptionAudits;
using GhaylStack.Modules.Auditing.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Auditing.Features.v1.GetExceptionAudits;

public sealed class GetExceptionAuditsQueryValidator : AbstractValidator<GetExceptionAuditsQuery>
{
    public GetExceptionAuditsQueryValidator(IStringLocalizer<AuditingResources> localizer)
    {
        this.CheckPeriod(localizer, static exceptions => (exceptions.FromUtc, exceptions.ToUtc));
    }
}
