using FluentValidation;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAuditsByCorrelation;
using GhaylStack.Modules.Auditing.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Auditing.Features.v1.GetAuditsByCorrelation;

public sealed class GetAuditsByCorrelationQueryValidator : AbstractValidator<GetAuditsByCorrelationQuery>
{
    public GetAuditsByCorrelationQueryValidator(IStringLocalizer<AuditingResources> localizer)
    {
        RuleFor(filter => filter.CorrelationId).NotEmpty();
        this.CheckPeriod(localizer, static filter => (filter.FromUtc, filter.ToUtc));
    }
}
