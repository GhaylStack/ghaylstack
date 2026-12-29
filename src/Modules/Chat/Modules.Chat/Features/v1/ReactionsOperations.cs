using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Chat.Contracts.Authorization;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Diagnostics.CodeAnalysis;

namespace GhaylStack.Modules.Chat.Features.v1.Reactions.AddReaction
{
    public static class AddReactionEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record AddReactionBody(string Emoji);

        internal static RouteHandlerBuilder MapAddReactionEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/messages/{id:guid}/reactions",
                static (
                    Guid id,
                    [FromBody] AddReactionBody body,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Empty(mediator.Send(new AddReactionCommand(id, body.Emoji), cancellationToken)))
                .RequirePermission(ChatPermissions.Messages.Send)
                .DescribeOperation("AddReaction", "Toggle on a reaction emoji on a message");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Reactions.RemoveReaction
{
    public static class RemoveReactionEndpoint
    {
        internal static RouteHandlerBuilder MapRemoveReactionEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/messages/{id:guid}/reactions/{emoji}",
                static (Guid id, string emoji, IMediator mediator, CancellationToken cancellationToken) =>
                {
                    var message = new RemoveReactionCommand(id, Uri.UnescapeDataString(emoji));
                    return HttpReply.Empty(mediator.Send(message, cancellationToken));
                })
                .RequirePermission(ChatPermissions.Messages.Send)
                .DescribeOperation("RemoveReaction", "Toggle off a reaction emoji on a message");
    }
}
