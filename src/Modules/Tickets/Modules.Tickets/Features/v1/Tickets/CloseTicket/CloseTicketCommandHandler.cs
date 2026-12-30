using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.CloseTicket;

public sealed class CloseTicketCommandHandler(TicketsDbContext dbContext, TicketServiceLevels sla)
    : ICommandHandler<CloseTicketCommand, Guid>
{
    private readonly TicketMutation _tickets = new(dbContext, sla);

    public ValueTask<Guid> Handle(CloseTicketCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _tickets.ApplyAsync(command.TicketId, static ticket => ticket.Close(), cancellationToken);
    }
}