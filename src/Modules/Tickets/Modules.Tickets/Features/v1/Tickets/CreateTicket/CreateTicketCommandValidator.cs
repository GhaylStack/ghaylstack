using FluentValidation;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.CreateTicket;

public sealed class CreateTicketCommandValidator : AbstractValidator<CreateTicketCommand>
{
    public CreateTicketCommandValidator()
    {
        RuleFor(static command => command.Category).MaximumLength(80);
        RuleFor(static command => command.Title)
            .NotEmpty()
            .MaximumLength(160);
        RuleFor(static command => command.Description).MaximumLength(4096);
    }
}
