using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Localization;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.UpdateTicket;

public sealed class UpdateTicketCommandHandler(
    TicketsDbContext dbContext,
    TicketServiceLevels sla) : ICommandHandler<UpdateTicketCommand, Guid>
{
    public async ValueTask<Guid> Handle(UpdateTicketCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        var transaction = await sla.LockAsync(cancellationToken).ConfigureAwait(false);
        await using var lease = transaction.ConfigureAwait(false);
        var scope = await sla.VisibleAsync(cancellationToken).ConfigureAwait(false);
        var ticket = await scope.AsTracking()
            .SingleOrDefaultAsync(t => t.Id == command.TicketId, cancellationToken).ConfigureAwait(false);

        if (ticket is null)
        {
            const string key = "Tickets.TicketNotFound";
            throw new NotFoundException(key).Localized<TicketsResources>("Tickets.TicketNotFound", command.TicketId);
        }

        ticket.UpdateDetails(command.Title, command.Description, command.Priority);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return ticket.Id;
    }
}
