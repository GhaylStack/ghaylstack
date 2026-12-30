using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.AssignTicket;

public sealed class AssignTicketCommandHandler(TicketsDbContext dbContext, TicketServiceLevels sla)
    : ICommandHandler<AssignTicketCommand, Guid>
{
    private readonly TicketMutation _tickets = new(dbContext, sla);

    public ValueTask<Guid> Handle(AssignTicketCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _tickets.ApplyAsync(
            command.TicketId,
            ticket => ticket.Assign(command.AssigneeUserId),
            cancellationToken);
    }
}