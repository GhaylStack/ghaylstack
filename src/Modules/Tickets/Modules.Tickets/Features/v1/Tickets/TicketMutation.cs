using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Domain;
using GhaylStack.Modules.Tickets.Localization;
using GhaylStack.Modules.Tickets.Sla;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets;

internal sealed class TicketMutation(TicketsDbContext dbContext, TicketServiceLevels sla)
{
    internal ValueTask<Guid> ApplyAsync(Guid ticketId, Action<Ticket> change, CancellationToken cancellationToken)
    {
        return ExecuteAsync(ticketId, change, includeDeleted: false, cancellationToken);
    }

    internal ValueTask<Guid> RestoreAsync(Guid ticketId, CancellationToken cancellationToken)
    {
        return ExecuteAsync(ticketId, static ticket => ticket.Restore(), includeDeleted: true, cancellationToken);
    }

    private async ValueTask<Guid> ExecuteAsync(
        Guid ticketId,
        Action<Ticket> change,
        bool includeDeleted,
        CancellationToken cancellationToken)
    {
        await using IDbContextTransaction transaction = await sla.LockAsync(cancellationToken);
        IQueryable<Ticket> visible = await sla.VisibleAsync(cancellationToken);
        if (includeDeleted)
        {
            visible = visible.IgnoreQueryFilters([QueryFilters.SoftDelete]);
        }

        Ticket ticket = await visible.AsTracking()
            .FirstOrDefaultAsync(candidate => candidate.Id == ticketId, cancellationToken)
            ?? throw new NotFoundException($"Ticket {ticketId} not found.")
                .Localized<TicketsResources>("Tickets.TicketNotFound", ticketId);

        change(ticket);

        // The save interceptor delivers aggregate events while the tenant lock is still held.
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ticket.Id;
    }
}