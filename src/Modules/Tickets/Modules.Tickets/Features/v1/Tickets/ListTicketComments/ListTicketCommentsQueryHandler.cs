using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Localization;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.ListTicketComments;

public sealed class ListTicketCommentsQueryHandler(
    TicketsDbContext dbContext,
    TicketServiceLevels sla) : IQueryHandler<ListTicketCommentsQuery, IReadOnlyList<TicketCommentDto>>
{
    public async ValueTask<IReadOnlyList<TicketCommentDto>> Handle(
        ListTicketCommentsQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var scope = await sla.VisibleAsync(cancellationToken).ConfigureAwait(false);
        if (!await scope.AnyAsync(t => t.Id == query.TicketId, cancellationToken).ConfigureAwait(false))
        {
            const string key = "Tickets.TicketNotFound";
            throw new NotFoundException(key).Localized<TicketsResources>("Tickets.TicketNotFound", query.TicketId);
        }

        return await dbContext.TicketComments.AsNoTracking()
            .Where(c => c.TicketId == query.TicketId)
            .OrderBy(c => c.CreatedAtUtc)
            .ThenBy(c => c.Id)
            .Select(c => new TicketCommentDto(c.Id, c.TicketId, c.AuthorUserId, c.Body, c.CreatedAtUtc))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }
}
