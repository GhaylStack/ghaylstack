using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Domain;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.ReopenTicket;

public sealed class ReopenTicketCommandHandler(TicketsDbContext dbContext, TicketServiceLevels sla)
    : ICommandHandler<ReopenTicketCommand, Guid>
{
    private readonly TicketMutation _tickets = new(dbContext, sla);

    public ValueTask<Guid> Handle(ReopenTicketCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _tickets.ApplyAsync(command.TicketId, Reopen, cancellationToken);

        void Reopen(Ticket ticket)
        {
            TicketStatus previous = ticket.Status;
            ticket.Reopen();
            if (ticket.Status != previous)
            {
                sla.ResolutionChanged(ticket, previous, sla.Now);
            }
        }
    }
}