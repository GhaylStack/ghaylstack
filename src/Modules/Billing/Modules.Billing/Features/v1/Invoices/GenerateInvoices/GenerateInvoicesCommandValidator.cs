using FluentValidation;
using GhaylStack.Modules.Billing.Contracts.v1.Invoices;

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.GenerateInvoices;

public sealed class GenerateInvoicesCommandValidator : AbstractValidator<GenerateInvoicesCommand>
{
    public GenerateInvoicesCommandValidator()
    {
        RuleFor(static command => command.PeriodYear).InclusiveBetween(2000, 2100);
        RuleFor(static command => command.PeriodMonth).InclusiveBetween(1, 12);
    }
}
