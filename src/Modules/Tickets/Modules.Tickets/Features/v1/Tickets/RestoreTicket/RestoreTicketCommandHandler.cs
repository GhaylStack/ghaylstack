using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.RestoreTicket;

public sealed class RestoreTicketCommandHandler(TicketsDbContext dbContext, TicketServiceLevels sla)
    : ICommandHandler<RestoreTicketCommand, Guid>
{
    private readonly TicketMutation _tickets = new(dbContext, sla);

    public ValueTask<Guid> Handle(RestoreTicketCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _tickets.RestoreAsync(command.TicketId, cancellationToken);
    }
}