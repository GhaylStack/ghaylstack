using FluentValidation;
using GhaylStack.Modules.Billing.Contracts.v1.Invoices;

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.GenerateInvoices;

public sealed class GenerateInvoicesCommandValidator : AbstractValidator<GenerateInvoicesCommand>
{
    private const int FirstInvoiceYear = 2000;
    private const int LastInvoiceYear = 2100;

    public GenerateInvoicesCommandValidator()
    {
        RuleFor(command => command.PeriodYear)
            .InclusiveBetween(FirstInvoiceYear, LastInvoiceYear);

        RuleFor(command => command.PeriodMonth)
            .InclusiveBetween(1, 12);
    }
}
