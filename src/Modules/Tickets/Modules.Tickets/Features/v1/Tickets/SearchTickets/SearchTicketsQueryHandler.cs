using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Domain;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.SearchTickets;

public sealed class SearchTicketsQueryHandler(TicketsDbContext dbContext, TicketServiceLevels sla)
    : IQueryHandler<SearchTicketsQuery, PagedResponse<TicketDto>>
{
    public async ValueTask<PagedResponse<TicketDto>> Handle(
        SearchTicketsQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var visible = await sla.VisibleAsync(cancellationToken);
        var now = sla.Now;
        var matches = Filter(visible.AsNoTracking().IgnoreAutoIncludes(), query, now);

        var page = Math.Max(1, query.PageNumber);
        var size = query.PageSize is >= 1 and <= 200 ? query.PageSize : 20;
        var offset = (long)(page - 1) * size;
        var count = await matches.LongCountAsync(cancellationToken);
        var pages = checked((int)(count / size + (count % size == 0 ? 0 : 1)));

        IReadOnlyCollection<TicketDto> items = Array.Empty<TicketDto>();
        if (offset < count)
        {
            var comments = dbContext.TicketComments.AsNoTracking();
            var rows = await Sort(matches, query.SortBy, query.SortDir)
                .Skip(checked((int)offset))
                .Take(size)
                .Include(ticket => ticket.SlaTargets)
                .Select(ticket => new PageRow(
                    ticket,
                    comments.Count(comment => comment.TicketId == ticket.Id)))
                .ToListAsync(cancellationToken);

            items = rows.Select(row => row.Ticket.ToDto(row.CommentCount, now)).ToArray();
        }

        return new PagedResponse<TicketDto>
        {
            Items = items,
            PageNumber = page,
            PageSize = size,
            TotalCount = count,
            TotalPages = pages
        };
    }

    private static IQueryable<Ticket> Filter(IQueryable<Ticket> source, SearchTicketsQuery query, DateTime now)
    {
        if (query.Status is { } status)
        {
            source = source.Where(ticket => ticket.Status == status);
        }

        if (query.Priority is { } priority)
        {
            source = source.Where(ticket => ticket.Priority == priority);
        }

        if (query.AssignedToUserId is { } owner)
        {
            source = source.Where(ticket => ticket.AssignedToUserId == owner);
        }

        if (query.ReporterUserId is { } reporter)
        {
            source = source.Where(ticket => ticket.ReporterUserId == reporter);
        }

        if (query.OverdueOnly)
        {
            source = source.Where(ticket => ticket.SlaTargets.Any(
                target => target.ActualAtUtc == null && target.DueAtUtc < now));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{query.Search.Trim()}%";
            source = source.Where(ticket =>
                EF.Functions.ILike(ticket.Title, pattern) ||
                EF.Functions.ILike(ticket.Number, pattern) ||
                (ticket.Description != null && EF.Functions.ILike(ticket.Description, pattern)));
        }

        return source;
    }

    private static IOrderedQueryable<Ticket> Sort(IQueryable<Ticket> source, string? field, string? direction)
    {
        var ascending = string.Equals(direction, "asc", StringComparison.OrdinalIgnoreCase);

        IOrderedQueryable<Ticket> By<TKey>(Expression<Func<Ticket, TKey>> key) =>
            ascending ? source.OrderBy(key) : source.OrderByDescending(key);

        var ordered = field?.ToUpperInvariant() switch
        {
            "TITLE" => By(ticket => ticket.Title),
            "PRIORITY" => By(ticket => ticket.Priority),
            "STATUS" => By(ticket => ticket.Status),
            "NUMBER" => By(ticket => ticket.Number),
            _ => By(ticket => ticket.CreatedAtUtc)
        };

        return ordered.ThenBy(ticket => ticket.Id);
    }

    private sealed record PageRow(Ticket Ticket, int CommentCount);
}
