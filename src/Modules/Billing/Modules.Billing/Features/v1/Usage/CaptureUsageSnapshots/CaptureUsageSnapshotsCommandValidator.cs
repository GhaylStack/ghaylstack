using FluentValidation;
using GhaylStack.Modules.Billing.Contracts.v1.Usage;

namespace GhaylStack.Modules.Billing.Features.v1.Usage.CaptureUsageSnapshots;

public sealed class CaptureUsageSnapshotsCommandValidator : AbstractValidator<CaptureUsageSnapshotsCommand>
{
    private const int FirstYear = 2000;
    private const int LastYear = 2100;

    public CaptureUsageSnapshotsCommandValidator()
    {
        RuleFor(snapshot => snapshot.TenantId).NotEmpty().MaximumLength(64);
        RuleFor(snapshot => snapshot.PeriodYear).InclusiveBetween(FirstYear, LastYear);
        RuleFor(snapshot => snapshot.PeriodMonth).InclusiveBetween(1, 12);
    }
}
