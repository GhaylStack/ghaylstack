#nullable enable

using FluentValidation;
using GhaylStack.Framework.Web.Validation;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.ApproveTopupRequest;

public sealed class ApproveTopupRequestCommandValidator : AbstractValidator<ApproveTopupRequestCommand>
{
    public ApproveTopupRequestCommandValidator() =>
        CommandFields.RequireId(this, static command => command.Id);
}
