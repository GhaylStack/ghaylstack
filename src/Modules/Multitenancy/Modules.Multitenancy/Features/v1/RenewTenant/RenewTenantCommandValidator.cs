using FluentValidation;
using GhaylStack.Modules.Multitenancy.Contracts.v1.RenewTenant;
using GhaylStack.Modules.Multitenancy.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Multitenancy.Features.v1.RenewTenant;

public sealed class RenewTenantCommandValidator : AbstractValidator<RenewTenantCommand>
{
    public RenewTenantCommandValidator(IStringLocalizer<MultitenancyResources> localizer)
    {
        RuleFor(renewal => renewal.TenantId).NotEmpty();
        RuleFor(renewal => renewal.PlanKey).OptionalPlanKey(localizer);
    }
}
