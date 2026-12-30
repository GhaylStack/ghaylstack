using FluentValidation;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.RejectTopupRequest;

public sealed class RejectTopupRequestCommandValidator : AbstractValidator<RejectTopupRequestCommand>
{
    private const int MaximumReasonLength = 512;

    public RejectTopupRequestCommandValidator()
    {
        RuleFor(command => command.Id)
            .NotEmpty();

        RuleFor(command => command.Reason)
            .MaximumLength(MaximumReasonLength);
    }
}
