using FluentValidation;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.ApproveTopupRequest;

public sealed class ApproveTopupRequestCommandValidator : AbstractValidator<ApproveTopupRequestCommand>
{
    public ApproveTopupRequestCommandValidator()
    {
        RuleFor(static command => command.Id).NotEmpty();
    }
}
