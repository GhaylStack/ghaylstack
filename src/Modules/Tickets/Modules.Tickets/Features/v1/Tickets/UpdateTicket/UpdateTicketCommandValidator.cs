using FluentValidation;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.UpdateTicket;

public sealed class UpdateTicketCommandValidator : AbstractValidator<UpdateTicketCommand>
{
    private const int TitleLimit = 160;
    private const int DescriptionLimit = 4096;

    public UpdateTicketCommandValidator()
    {
        RuleFor(ticket => ticket.TicketId).NotEmpty();
        RuleFor(ticket => ticket.Title).NotEmpty().MaximumLength(TitleLimit);
        RuleFor(ticket => ticket.Description).MaximumLength(DescriptionLimit);
        RuleFor(ticket => ticket.Priority).IsInEnum();
    }
}
