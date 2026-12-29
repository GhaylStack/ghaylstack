using FluentValidation;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAuditsByTrace;
using GhaylStack.Modules.Auditing.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Auditing.Features.v1.GetAuditsByTrace;

public sealed class GetAuditsByTraceQueryValidator : AbstractValidator<GetAuditsByTraceQuery>
{
    public GetAuditsByTraceQueryValidator(IStringLocalizer<AuditingResources> localizer)
    {
        RuleFor(filter => filter.TraceId).NotEmpty();
        this.CheckPeriod(localizer, static filter => (filter.FromUtc, filter.ToUtc));
    }
}
