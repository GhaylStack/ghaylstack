using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Notifications.Contracts.Authorization;
using GhaylStack.Modules.Notifications.Contracts.v1.Commands;
using GhaylStack.Modules.Notifications.Contracts.v1.Queries;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Notifications.Features.v1.GetUnreadCount
{
    public static class GetUnreadCountEndpoint
    {
        internal static RouteHandlerBuilder MapGetUnreadCountEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/unread-count",
                static (IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Value(mediator.Send(new GetUnreadCountQuery(), cancellationToken)))
                .RequirePermission(NotificationPermissions.Inbox.View)
                .DescribeOperation("GetUnreadNotificationCount", "Count of caller's unread notifications (bell badge)");
    }
}

namespace GhaylStack.Modules.Notifications.Features.v1.ListNotifications
{
    public static class ListNotificationsEndpoint
    {
        internal static RouteHandlerBuilder MapListNotificationsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/",
                static (
                    bool? unreadOnly,
                    int? page,
                    int? pageSize,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    var message = new ListNotificationsQuery(unreadOnly ?? false, page ?? 1, pageSize ?? 50);
                    return HttpReply.Value(mediator.Send(message, cancellationToken));
                })
                .RequirePermission(NotificationPermissions.Inbox.View)
                .DescribeOperation("ListNotifications", "List the caller's notifications (newest first)");
    }
}

namespace GhaylStack.Modules.Notifications.Features.v1.MarkAllNotificationsRead
{
    public static class MarkAllNotificationsReadEndpoint
    {
        internal static RouteHandlerBuilder MapMarkAllNotificationsReadEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/read-all",
                static async Task<IResult> (IMediator mediator, CancellationToken cancellationToken) =>
                {
                    var value = await mediator.Send(new MarkAllNotificationsReadCommand(), cancellationToken).ConfigureAwait(false);
                    return Results.Ok(new { updated = value });
                })
                .RequirePermission(NotificationPermissions.Inbox.MarkRead)
                .DescribeOperation(
                    "MarkAllNotificationsRead",
                    "Mark every unread notification for the caller as read; returns the count updated");
    }
}

namespace GhaylStack.Modules.Notifications.Features.v1.MarkNotificationRead
{
    public static class MarkNotificationReadEndpoint
    {
        internal static RouteHandlerBuilder MapMarkNotificationReadEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/{id:guid}/read",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Empty(mediator.Send(new MarkNotificationReadCommand(id), cancellationToken)))
                .RequirePermission(NotificationPermissions.Inbox.MarkRead)
                .DescribeOperation("MarkNotificationRead", "Mark a single notification as read");
    }
}
