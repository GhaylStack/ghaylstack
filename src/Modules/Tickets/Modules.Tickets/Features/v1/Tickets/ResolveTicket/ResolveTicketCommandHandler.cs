using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Domain;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.ResolveTicket;

public sealed class ResolveTicketCommandHandler(TicketsDbContext dbContext, TicketServiceLevels sla)
    : ICommandHandler<ResolveTicketCommand, Guid>
{
    private readonly TicketMutation _tickets = new(dbContext, sla);

    public ValueTask<Guid> Handle(ResolveTicketCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _tickets.ApplyAsync(command.TicketId, Resolve, cancellationToken);

        void Resolve(Ticket ticket)
        {
            TicketStatus previous = ticket.Status;
            DateTime now = sla.Now;
            ticket.Resolve(command.ResolutionNote, now);
            if (ticket.Status != previous)
            {
                sla.ResolutionChanged(ticket, previous, now);
            }
        }
    }
}