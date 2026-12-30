using FluentValidation;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.CreateTopupRequest;

public sealed class CreateTopupRequestCommandValidator : AbstractValidator<CreateTopupRequestCommand>
{
    public CreateTopupRequestCommandValidator()
    {
        RuleFor(static command => command.Amount)
            .GreaterThan(0m)
            .LessThanOrEqualTo(1_000_000m);
        RuleFor(static command => command.Note).MaximumLength(512);
        RuleFor(static command => command.Currency).Matches(@"\A[A-Z]{3}\z");
    }
}
