using System;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Localization;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.DeleteTicket;

public sealed class DeleteTicketCommandHandler(TicketsDbContext dbContext, TicketServiceLevels sla)
    : ICommandHandler<DeleteTicketCommand, Unit>
{
    public async ValueTask<Unit> Handle(DeleteTicketCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var transaction = await sla.LockAsync(cancellationToken);
        var visible = await sla.VisibleAsync(cancellationToken);
        var id = command.TicketId;

        // Keep the children out of the change tracker during soft deletion.
        var ticket = await visible.IgnoreAutoIncludes().AsTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (ticket is null)
        {
            throw new NotFoundException($"Ticket {id} not found.")
                .Localized<TicketsResources>("Tickets.TicketNotFound", id);
        }

        dbContext.Tickets.Remove(ticket);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Unit.Value;
    }
}
