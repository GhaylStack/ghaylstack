using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Domain;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.SearchTickets;

public sealed class SearchTicketsQueryHandler(
    TicketsDbContext dbContext,
    TicketServiceLevels sla) : IQueryHandler<SearchTicketsQuery, PagedResponse<TicketDto>>
{
    public async ValueTask<PagedResponse<TicketDto>> Handle(
        SearchTicketsQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var page = Math.Max(1, query.PageNumber);
        var size = query.PageSize is >= 1 and <= 200 ? query.PageSize : 20;
        var offset = (long)(page - 1) * size;
        var scope = await sla.VisibleAsync(cancellationToken).ConfigureAwait(false);
        var now = sla.Now;
        var filtered = Filter(scope.AsNoTracking(), query, now);
        var total = await filtered.LongCountAsync(cancellationToken).ConfigureAwait(false);

        TicketDto[] items = [];
        if (offset < total)
        {
            var rows = await Sort(filtered, query.SortBy, query.SortDir)
                .Skip(checked((int)offset)).Take(size)
                .Include(t => t.SlaTargets)
                .Select(t => new
                {
                    Ticket = t,
                    CommentCount = dbContext.TicketComments.Count(c => c.TicketId == t.Id)
                })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            items = rows.Select(r => r.Ticket.ToDto(r.CommentCount, now)).ToArray();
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

    private static IQueryable<Ticket> Filter(IQueryable<Ticket> tickets, SearchTicketsQuery query, DateTime now)
    {
        if (query.Status is { } status)
        {
            tickets = tickets.Where(t => t.Status == status);
        }

        if (query.Priority is { } priority)
        {
            tickets = tickets.Where(t => t.Priority == priority);
        }

        if (query.AssignedToUserId is { } assignee)
        {
            tickets = tickets.Where(t => t.AssignedToUserId == assignee);
        }

        if (query.ReporterUserId is { } reporter)
        {
            tickets = tickets.Where(t => t.ReporterUserId == reporter);
        }

        if (query.OverdueOnly)
        {
            tickets = tickets.Where(t => t.SlaTargets.Any(
                target => target.ActualAtUtc == null && target.DueAtUtc < now));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{query.Search.Trim()}%";
            tickets = tickets.Where(t =>
                EF.Functions.ILike(t.Title, pattern) ||
                EF.Functions.ILike(t.Number, pattern) ||
                (t.Description != null && EF.Functions.ILike(t.Description, pattern)));
        }

        return tickets;
    }

    private static IOrderedQueryable<Ticket> Sort(IQueryable<Ticket> tickets, string? field, string? direction)
    {
        var ascending = string.Equals(direction, "asc", StringComparison.OrdinalIgnoreCase);
        var ordered = field?.ToUpperInvariant() switch
        {
            "TITLE" => ascending ? tickets.OrderBy(t => t.Title) : tickets.OrderByDescending(t => t.Title),
            "PRIORITY" => ascending ? tickets.OrderBy(t => t.Priority) : tickets.OrderByDescending(t => t.Priority),
            "STATUS" => ascending ? tickets.OrderBy(t => t.Status) : tickets.OrderByDescending(t => t.Status),
            "NUMBER" => ascending ? tickets.OrderBy(t => t.Number) : tickets.OrderByDescending(t => t.Number),
            _ => ascending ? tickets.OrderBy(t => t.CreatedAtUtc) : tickets.OrderByDescending(t => t.CreatedAtUtc)
        };
        return ordered.ThenBy(t => t.Id);
    }
}
