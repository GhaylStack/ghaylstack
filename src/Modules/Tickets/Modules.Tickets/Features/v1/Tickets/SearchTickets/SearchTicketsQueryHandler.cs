using System;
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
        var asOf = sla.Now;
        var matches = Restrict(visible, query, asOf);
        var total = await matches.LongCountAsync(cancellationToken);
        var page = new PageWindow(query.PageNumber, query.PageSize, total);

        TicketDto[] items = [];
        if (page.Offset is int start)
        {
            var slice = Order(matches, query)
                .ThenBy(ticket => ticket.Id)
                .Skip(start)
                .Take(page.Size);
            items = await ReadPageAsync(slice, asOf, cancellationToken);
        }

        return new PagedResponse<TicketDto>
        {
            Items = items,
            TotalCount = total,
            TotalPages = page.TotalPages,
            PageSize = page.Size,
            PageNumber = page.Number
        };
    }

    private static IQueryable<Ticket> Restrict(
        IQueryable<Ticket> visible, SearchTicketsQuery query, DateTime asOf)
    {
        var matches =
            from ticket in visible.AsNoTracking().IgnoreAutoIncludes()
            where query.Status == null || ticket.Status == query.Status
            where query.Priority == null || ticket.Priority == query.Priority
            where query.ReporterUserId == null || ticket.ReporterUserId == query.ReporterUserId
            where query.AssignedToUserId == null || ticket.AssignedToUserId == query.AssignedToUserId
            select ticket;

        if (query.OverdueOnly)
        {
            matches = matches.Where(ticket => ticket.SlaTargets.Any(target =>
                target.DueAtUtc < asOf && target.ActualAtUtc == null));
        }

        if (query.Search?.Trim() is { Length: > 0 } text)
        {
            var pattern = $"%{text}%";
            matches = matches.Where(ticket =>
                EF.Functions.ILike(ticket.Number, pattern) ||
                EF.Functions.ILike(ticket.Title, pattern) ||
                (ticket.Description != null && EF.Functions.ILike(ticket.Description, pattern)));
        }

        return matches;
    }

    private static IOrderedQueryable<Ticket> Order(IQueryable<Ticket> matches, SearchTicketsQuery query)
    {
        var ascending = string.Equals(query.SortDir, "asc", StringComparison.OrdinalIgnoreCase);
        bool Is(string name) => string.Equals(query.SortBy, name, StringComparison.OrdinalIgnoreCase);

        IOrderedQueryable<Ticket> By<TKey>(Expression<Func<Ticket, TKey>> selector) =>
            ascending ? matches.OrderBy(selector) : matches.OrderByDescending(selector);

        if (Is(nameof(Ticket.Title))) return By(ticket => ticket.Title);
        if (Is(nameof(Ticket.Number))) return By(ticket => ticket.Number);
        if (Is(nameof(Ticket.Status))) return By(ticket => ticket.Status);
        if (Is(nameof(Ticket.Priority))) return By(ticket => ticket.Priority);
        return By(ticket => ticket.CreatedAtUtc);
    }

    private async Task<TicketDto[]> ReadPageAsync(
        IQueryable<Ticket> slice, DateTime asOf, CancellationToken cancellationToken)
    {
        // Keep the entity in the projection so EF populates the targets used by ToDto.
        var comments = dbContext.TicketComments.AsNoTracking();
        var projection =
            from ticket in slice.Include(ticket => ticket.SlaTargets)
            select new
            {
                Ticket = ticket,
                CommentCount = comments.Count(comment => comment.TicketId == ticket.Id)
            };

        var rows = await projection.ToArrayAsync(cancellationToken);
        return Array.ConvertAll(rows, row => row.Ticket.ToDto(row.CommentCount, asOf));
    }

    private readonly struct PageWindow
    {
        internal int Number { get; }
        internal int Size { get; }
        internal int TotalPages { get; }
        internal int? Offset { get; }

        internal PageWindow(int number, int size, long total)
        {
            Number = Math.Max(number, 1);
            Size = size is < 1 or > 200 ? 20 : size;
            TotalPages = total == 0 ? 0 : checked((int)(1 + (total - 1) / Size));

            // Even an out-of-range page with a 64-bit offset has valid metadata.
            var offset = (Number - 1L) * Size;
            Offset = offset < total ? checked((int)offset) : null;
        }
    }
}
