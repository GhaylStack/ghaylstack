using FluentValidation;
using GhaylStack.Modules.Multitenancy.Contracts.v1.AdjustTenantValidity;
using GhaylStack.Modules.Multitenancy.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Multitenancy.Features.v1.AdjustTenantValidity;

public sealed class AdjustTenantValidityCommandValidator : AbstractValidator<AdjustTenantValidityCommand>
{
    private const string RootTenant = "root";

    public AdjustTenantValidityCommandValidator(IStringLocalizer<MultitenancyResources> localizer)
    {
        RuleFor(change => change.TenantId)
            .NotEmpty()
            .Must(id => !string.Equals(id, RootTenant, StringComparison.Ordinal))
            .WithMessage(_ => localizer["Validation.RootTenantValidityImmutable"]);
        RuleFor(change => change.ValidUpto)
            .NotEmpty()
            .WithMessage(_ => localizer["Validation.ValidUptoRequired"]);
    }
}
