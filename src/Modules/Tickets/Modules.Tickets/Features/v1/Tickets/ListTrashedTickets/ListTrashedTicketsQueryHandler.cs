using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Domain;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.ListTrashedTickets;

public sealed class ListTrashedTicketsQueryHandler(TicketServiceLevels sla)
    : IQueryHandler<ListTrashedTicketsQuery, PagedResponse<TicketDto>>
{
    public async ValueTask<PagedResponse<TicketDto>> Handle(
        ListTrashedTicketsQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var page = Math.Max(1, query.PageNumber);
        var size = query.PageSize is >= 1 and <= 200 ? query.PageSize : 20;
        var offset = (long)(page - 1) * size;
        var scope = await sla.VisibleAsync(cancellationToken).ConfigureAwait(false);
        var trash = scope.AsNoTracking()
            .IgnoreQueryFilters([QueryFilters.SoftDelete])
            .Where(t => t.IsDeleted);
        var total = await trash.LongCountAsync(cancellationToken).ConfigureAwait(false);

        TicketDto[] items = [];
        if (offset < total)
        {
            var now = sla.Now;
            var tickets = await trash.OrderByDescending(t => t.DeletedOnUtc).ThenBy(t => t.Id)
                .Skip(checked((int)offset)).Take(size)
                .Include(t => t.SlaTargets)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            items = tickets.Select(t => t.ToDto(0, now)).ToArray();
        }

        return new PagedResponse<TicketDto>
        {
            Items = items,
            PageNumber = page,
            PageSize = size,
            TotalCount = total,
            TotalPages = checked((int)Math.Ceiling((decimal)total / size))
        };
    }
}
