using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Domain;
using GhaylStack.Modules.Tickets.Localization;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.GetTicketById;

public sealed class GetTicketByIdQueryHandler(
    TicketsDbContext dbContext,
    TicketServiceLevels sla) : IQueryHandler<GetTicketByIdQuery, TicketDto>
{
    public async ValueTask<TicketDto> Handle(GetTicketByIdQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var scope = await sla.VisibleAsync(cancellationToken).ConfigureAwait(false);
        var ticket = await scope.AsNoTracking().Include(t => t.SlaTargets)
            .SingleOrDefaultAsync(t => t.Id == query.TicketId, cancellationToken).ConfigureAwait(false);
        if (ticket is null)
        {
            const string key = "Tickets.TicketNotFound";
            throw new NotFoundException(key).Localized<TicketsResources>("Tickets.TicketNotFound", query.TicketId);
        }

        var count = await dbContext.TicketComments
            .CountAsync(c => c.TicketId == ticket.Id, cancellationToken).ConfigureAwait(false);
        return ticket.ToDto(count, sla.Now);
    }
}
