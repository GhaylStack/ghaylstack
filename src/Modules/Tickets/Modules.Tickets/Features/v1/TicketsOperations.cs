using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Tickets.Contracts.Authorization;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using System.Diagnostics.CodeAnalysis;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.AddTicketComment
{
    public static class AddTicketCommentEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record AddTicketCommentRequest(string Body);

        internal static RouteHandlerBuilder MapAddTicketCommentEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/tickets/{ticketId:guid}/comments",
                static (Guid ticketId, AddTicketCommentRequest body, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new AddTicketCommentCommand(ticketId, body.Body), ct)))
                .RequirePermission(TicketsPermissions.Tickets.Comment)
                .WithIdempotency()
                .DescribeOperation("AddTicketComment", "Add a comment to a ticket");
    }
}

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.AssignTicket
{
    public static class AssignTicketEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record AssignTicketRequest(Guid? AssigneeUserId);

        internal static RouteHandlerBuilder MapAssignTicketEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/tickets/{ticketId:guid}/assign",
                static (Guid ticketId, AssignTicketRequest body, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new AssignTicketCommand(ticketId, body.AssigneeUserId), ct)))
                .RequirePermission(TicketsPermissions.Tickets.Assign)
                .WithIdempotency()
                .DescribeOperation("AssignTicket", "Assign or reassign a ticket");
    }
}

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.CloseTicket
{
    public static class CloseTicketEndpoint
    {
        internal static RouteHandlerBuilder MapCloseTicketEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/tickets/{ticketId:guid}/close",
                static (Guid ticketId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new CloseTicketCommand(ticketId), ct)))
                .RequirePermission(TicketsPermissions.Tickets.Close)
                .WithIdempotency()
                .DescribeOperation("CloseTicket", "Close a resolved ticket");
    }
}

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.CreateTicket
{
    public static class CreateTicketEndpoint
    {
        internal static RouteHandlerBuilder MapCreateTicketEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/tickets",
                static (CreateTicketCommand command, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(command, ct)))
                .RequirePermission(TicketsPermissions.Tickets.Create)
                .WithIdempotency()
                .DescribeOperation("CreateTicket", "Create a ticket");
    }
}

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.DeleteTicket
{
    public static class DeleteTicketEndpoint
    {
        internal static RouteHandlerBuilder MapDeleteTicketEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/tickets/{ticketId:guid}",
                static (Guid ticketId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Empty(mediator.Send(new DeleteTicketCommand(ticketId), ct)))
                .RequirePermission(TicketsPermissions.Tickets.Delete)
                .DescribeOperation("DeleteTicket", "Soft-delete a ticket (restorable from trash)");
    }
}

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.GetTicketById
{
    public static class GetTicketByIdEndpoint
    {
        internal static RouteHandlerBuilder MapGetTicketByIdEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/tickets/{ticketId:guid}",
                static (Guid ticketId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new GetTicketByIdQuery(ticketId), ct)))
                .RequirePermission(TicketsPermissions.Tickets.View)
                .DescribeOperation("GetTicketById", "Get a ticket by id");
    }
}

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.ListTicketComments
{
    public static class ListTicketCommentsEndpoint
    {
        internal static RouteHandlerBuilder MapListTicketCommentsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/tickets/{ticketId:guid}/comments",
                static (Guid ticketId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new ListTicketCommentsQuery(ticketId), ct)))
                .RequirePermission(TicketsPermissions.Tickets.View)
                .DescribeOperation("ListTicketComments", "List the comments on a ticket");
    }
}

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.ListTrashedTickets
{
    public static class ListTrashedTicketsEndpoint
    {
        internal static RouteHandlerBuilder MapListTrashedTicketsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/tickets/trash",
                static (int? pageNumber, int? pageSize, IMediator mediator, CancellationToken ct) =>
                {
                    var message = new ListTrashedTicketsQuery(pageNumber ?? 1, pageSize ?? 20);
                    return HttpReply.Value(mediator.Send(message, ct));
                })
                .RequirePermission(TicketsPermissions.Tickets.Restore)
                .DescribeOperation("ListTrashedTickets", "List soft-deleted tickets");
    }
}

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.ReopenTicket
{
    public static class ReopenTicketEndpoint
    {
        internal static RouteHandlerBuilder MapReopenTicketEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/tickets/{ticketId:guid}/reopen",
                static (Guid ticketId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new ReopenTicketCommand(ticketId), ct)))
                .RequirePermission(TicketsPermissions.Tickets.Reopen)
                .WithIdempotency()
                .DescribeOperation("ReopenTicket", "Reopen a resolved or closed ticket");
    }
}

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.ResolveTicket
{
    public static class ResolveTicketEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record ResolveTicketRequest(string? ResolutionNote);

        internal static RouteHandlerBuilder MapResolveTicketEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/tickets/{ticketId:guid}/resolve",
                static (Guid ticketId, ResolveTicketRequest? body, IMediator mediator, CancellationToken ct) =>
                {
                    var message = new ResolveTicketCommand(ticketId, body?.ResolutionNote);
                    return HttpReply.Value(mediator.Send(message, ct));
                })
                .RequirePermission(TicketsPermissions.Tickets.Resolve)
                .WithIdempotency()
                .DescribeOperation("ResolveTicket", "Mark a ticket as resolved");
    }
}

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.RestoreTicket
{
    public static class RestoreTicketEndpoint
    {
        internal static RouteHandlerBuilder MapRestoreTicketEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/tickets/{ticketId:guid}/restore",
                static (Guid ticketId, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(new RestoreTicketCommand(ticketId), ct)))
                .RequirePermission(TicketsPermissions.Tickets.Restore)
                .WithIdempotency()
                .DescribeOperation("RestoreTicket", "Restore a soft-deleted ticket");
    }
}

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.UpdateTicket
{
    public static class UpdateTicketEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record UpdateTicketRequest(
            string Title,
            string? Description,
            TicketPriority Priority);

        internal static RouteHandlerBuilder MapUpdateTicketEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPut("/tickets/{ticketId:guid}",
                static (Guid ticketId, UpdateTicketRequest body, IMediator mediator, CancellationToken ct) =>
                {
                    var message = new UpdateTicketCommand(
                        ticketId,
                        body.Title,
                        body.Description,
                        body.Priority);
                    return HttpReply.Value(mediator.Send(message, ct));
                })
                .RequirePermission(TicketsPermissions.Tickets.Update)
                .WithIdempotency()
                .DescribeOperation("UpdateTicket", "Edit a ticket's title, description, and priority");
    }
}
