using System;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Tickets.Contracts.Authorization;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.SearchTickets;

public static class SearchTicketsEndpoint
{
    internal static RouteHandlerBuilder MapSearchTicketsEndpoint(this IEndpointRouteBuilder endpoints)
    {
        var route = endpoints.MapGet("/tickets", static async Task<Ok<PagedResponse<TicketDto>>> (
            string? search,
            bool? overdueOnly,
            TicketStatus? status,
            TicketPriority? priority,
            Guid? assignedToUserId,
            Guid? reporterUserId,
            int? pageNumber,
            int? pageSize,
            string? sortBy,
            string? sortDir,
            IMediator mediator,
            CancellationToken cancellationToken) =>
        {
            var query = new SearchTicketsQuery
            {
                Search = search,
                Status = status,
                Priority = priority,
                OverdueOnly = overdueOnly.GetValueOrDefault(),
                AssignedToUserId = assignedToUserId,
                ReporterUserId = reporterUserId,
                SortBy = sortBy,
                SortDir = sortDir,
                // The query handler owns paging policy for explicitly supplied values.
                PageNumber = pageNumber.GetValueOrDefault(1),
                PageSize = pageSize.GetValueOrDefault(20)
            };

            var page = await mediator.Send(query, cancellationToken).ConfigureAwait(false);
            return TypedResults.Ok(page);
        });

        route.RequireAuthorization().RequirePermission(TicketsPermissions.Tickets.View);
        return route.WithName("SearchTickets").WithSummary("Search tickets");
    }
}
