using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Localization;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.ListTicketComments;

public sealed class ListTicketCommentsQueryHandler(TicketsDbContext dbContext, TicketServiceLevels sla)
    : IQueryHandler<ListTicketCommentsQuery, IReadOnlyList<TicketCommentDto>>
{
    public async ValueTask<IReadOnlyList<TicketCommentDto>> Handle(
        ListTicketCommentsQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var visible = await sla.VisibleAsync(cancellationToken);
        var id = query.TicketId;
        if (!await visible.AsNoTracking().AnyAsync(ticket => ticket.Id == id, cancellationToken))
        {
            throw new NotFoundException("Tickets.TicketNotFound")
                .Localized<TicketsResources>("Tickets.TicketNotFound", id);
        }

        return await dbContext.TicketComments.AsNoTracking()
            .Where(comment => comment.TicketId == id)
            .OrderBy(comment => comment.CreatedAtUtc)
            .ThenBy(comment => comment.Id)
            .Select(comment => new TicketCommentDto(
                comment.Id, comment.TicketId, comment.AuthorUserId, comment.Body, comment.CreatedAtUtc))
            .ToListAsync(cancellationToken);
    }
}
