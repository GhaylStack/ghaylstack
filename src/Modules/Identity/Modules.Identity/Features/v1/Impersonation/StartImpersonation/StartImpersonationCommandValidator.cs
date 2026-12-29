using FluentValidation;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.StartImpersonation;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Features.v1.Impersonation.StartImpersonation;

public sealed class StartImpersonationCommandValidator : AbstractValidator<StartImpersonationCommand>
{
    public const int MaxImpersonationMinutes = 60;

    public StartImpersonationCommandValidator(IStringLocalizer<SharedResources> localizer)
    {
        RuleFor(grant => grant.TargetUserId).Cascade(CascadeMode.Stop).NotEmpty();
        RuleFor(grant => grant.TargetTenantId).Cascade(CascadeMode.Stop).NotEmpty();
        RuleFor(grant => grant.DurationMinutes)
            .GreaterThan(0)
            .LessThanOrEqualTo(MaxImpersonationMinutes)
            .WithMessage(_ => localizer["Validation.ImpersonationDurationRange", MaxImpersonationMinutes]);
    }
}
