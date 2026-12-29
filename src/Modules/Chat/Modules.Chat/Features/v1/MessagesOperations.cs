using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Chat.Contracts.Authorization;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Diagnostics.CodeAnalysis;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.DeleteMessage
{
    public static class DeleteMessageEndpoint
    {
        internal static RouteHandlerBuilder MapDeleteMessageEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/messages/{id:guid}",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Empty(mediator.Send(new DeleteMessageCommand(id), cancellationToken)))
                .RequirePermission(ChatPermissions.Messages.DeleteOwn)
                .DescribeOperation(
                    "DeleteMessage",
                    "Delete a message — author can delete own; moderators can delete any");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Messages.EditMessage
{
    public static class EditMessageEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record EditMessageBody(string Body);

        internal static RouteHandlerBuilder MapEditMessageEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPut("/messages/{id:guid}",
                static (
                    Guid id,
                    [FromBody] EditMessageBody body,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Empty(mediator.Send(new EditMessageCommand(id, body.Body), cancellationToken)))
                .RequirePermission(ChatPermissions.Messages.EditOwn)
                .DescribeOperation("UpdateMessage", "Edit a message — author only");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Messages.GetPinnedMessages
{
    public static class GetPinnedMessagesEndpoint
    {
        internal static RouteHandlerBuilder MapGetPinnedMessagesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/channels/{id:guid}/pinned",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Value(mediator.Send(new GetPinnedMessagesQuery(id), cancellationToken)))
                .RequirePermission(ChatPermissions.Channels.View)
                .DescribeOperation("ListPinnedMessages", "Pinned messages in a channel — most recently pinned first");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Messages.ListChannelMessages
{
    public static class ListChannelMessagesEndpoint
    {
        internal static RouteHandlerBuilder MapListChannelMessagesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/channels/{id:guid}/messages",
                static (
                    Guid id,
                    Guid? before,
                    int? pageSize,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    var message = new ListChannelMessagesQuery(id, before, pageSize ?? 50);
                    return HttpReply.Value(mediator.Send(message, cancellationToken));
                })
                .RequirePermission(ChatPermissions.Channels.View)
                .DescribeOperation(
                    "ListChannelMessages",
                    "List top-level messages in a channel (cursor-paged, reverse chronological)");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Messages.ListMessageReplies
{
    public static class ListMessageRepliesEndpoint
    {
        internal static RouteHandlerBuilder MapListMessageRepliesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/messages/{id:guid}/replies",
                static (
                    Guid id,
                    Guid? before,
                    int? pageSize,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    var message = new ListMessageRepliesQuery(id, before, pageSize ?? 50);
                    return HttpReply.Value(mediator.Send(message, cancellationToken));
                })
                .RequirePermission(ChatPermissions.Channels.View)
                .DescribeOperation(
                    "ListMessageReplies",
                    "List replies to a thread parent message (newest first, cursor-paged)");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Messages.PinMessage
{
    public static class PinMessageEndpoint
    {
        internal static RouteHandlerBuilder MapPinMessageEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/messages/{id:guid}/pin",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Empty(mediator.Send(new PinMessageCommand(id), cancellationToken)))
                .RequirePermission(ChatPermissions.Messages.Send)
                .DescribeOperation("PinMessage", "Pin a message to its channel");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Messages.SendMessage
{
    public static class SendMessageEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record SendMessageBody(
            string? Body,
            Guid? ParentMessageId,
            IReadOnlyList<SendMessageAttachmentInput>? Attachments);

        internal static RouteHandlerBuilder MapSendMessageEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/channels/{id:guid}/messages",
                static (
                    Guid id,
                    [FromBody] SendMessageBody body,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    var message = new SendMessageCommand(
                        id,
                        body.Body,
                        body.ParentMessageId,
                        body.Attachments ?? []);
                    return HttpReply.Value(mediator.Send(message, cancellationToken));
                })
                .RequirePermission(ChatPermissions.Messages.Send)
                .WithIdempotency()
                .DescribeOperation(
                    "SendMessage",
                    "Send a message to a channel — supports replies (parentMessageId) and attachments");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Messages.UnpinMessage
{
    public static class UnpinMessageEndpoint
    {
        internal static RouteHandlerBuilder MapUnpinMessageEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/messages/{id:guid}/pin",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Empty(mediator.Send(new UnpinMessageCommand(id), cancellationToken)))
                .RequirePermission(ChatPermissions.Messages.Send)
                .DescribeOperation("UnpinMessage", "Remove a pin from a message");
    }
}
