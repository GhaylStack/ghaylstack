using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Chat.Contracts.Authorization;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Diagnostics.CodeAnalysis;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.AddChannelMembers
{
    public static class AddChannelMembersEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record AddMembersBody(IReadOnlyList<string> UserIds);

        internal static RouteHandlerBuilder MapAddChannelMembersEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/channels/{id:guid}/members",
                static (
                    Guid id,
                    [FromBody] AddMembersBody body,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Empty(mediator.Send(new AddChannelMembersCommand(id, body.UserIds), cancellationToken)))
                .RequirePermission(ChatPermissions.Channels.View)
                .DescribeOperation("AddChannelMembers", "Invite users to a channel");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Channels.ArchiveChannel
{
    public static class ArchiveChannelEndpoint
    {
        internal static RouteHandlerBuilder MapArchiveChannelEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/channels/{id:guid}",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Empty(mediator.Send(new ArchiveChannelCommand(id), cancellationToken)))
                .RequirePermission(ChatPermissions.Channels.Create)
                .DescribeOperation("ArchiveChannel", "Soft-archive a channel (channel admin only)");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Channels.CreateChannel
{
    public static class CreateChannelEndpoint
    {
        internal static RouteHandlerBuilder MapCreateChannelEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/channels",
                static (CreateChannelCommand command, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Value(mediator.Send(command, cancellationToken)))
                .RequirePermission(ChatPermissions.Channels.Create)
                .DescribeOperation("CreateChannel", "Create a new named chat channel");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Channels.DiscoverChannels
{
    public static class DiscoverChannelsEndpoint
    {
        internal static RouteHandlerBuilder MapDiscoverChannelsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/channels/discover",
                static (
                    string? search,
                    int? page,
                    int? pageSize,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    var message = new DiscoverChannelsQuery(search, page ?? 1, pageSize ?? 50);
                    return HttpReply.Value(mediator.Send(message, cancellationToken));
                })
                .RequirePermission(ChatPermissions.Channels.View)
                .DescribeOperation("DiscoverChannels", "List public channels the current user is NOT yet in");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Channels.FindOrCreateDm
{
    public static class FindOrCreateDmEndpoint
    {
        internal static RouteHandlerBuilder MapFindOrCreateDmEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/dms",
                static (FindOrCreateDmCommand command, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Value(mediator.Send(command, cancellationToken)))
                .RequirePermission(ChatPermissions.Channels.Create)
                .DescribeOperation("FindOrCreateDm", "Find existing DM or create a new DM / group DM");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Channels.GetChannelById
{
    public static class GetChannelByIdEndpoint
    {
        internal static RouteHandlerBuilder MapGetChannelByIdEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/channels/{id:guid}",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Value(mediator.Send(new GetChannelByIdQuery(id), cancellationToken)))
                .RequirePermission(ChatPermissions.Channels.View)
                .DescribeOperation("GetChannelById", "Get a single channel with members and unread count");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Channels.ListMyChannels
{
    public static class ListMyChannelsEndpoint
    {
        internal static RouteHandlerBuilder MapListMyChannelsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/channels",
                static (int? page, int? pageSize, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Value(mediator.Send(new ListMyChannelsQuery(page ?? 1, pageSize ?? 50), cancellationToken)))
                .RequirePermission(ChatPermissions.Channels.View)
                .DescribeOperation(
                    "ListMyChannels",
                    "List channels the current user is a member of, newest activity first");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Channels.MarkChannelRead
{
    public static class MarkChannelReadEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record MarkChannelReadBody(Guid MessageId);

        internal static RouteHandlerBuilder MapMarkChannelReadEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/channels/{id:guid}/read",
                static (
                    Guid id,
                    [FromBody] MarkChannelReadBody body,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Empty(mediator.Send(new MarkChannelReadCommand(id, body.MessageId), cancellationToken)))
                .RequirePermission(ChatPermissions.Channels.View)
                .DescribeOperation("MarkChannelRead", "Advance the caller's last-read marker in a channel");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Channels.RemoveChannelMember
{
    public static class RemoveChannelMemberEndpoint
    {
        internal static RouteHandlerBuilder MapRemoveChannelMemberEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/channels/{id:guid}/members/{userId}",
                static (Guid id, string userId, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Empty(mediator.Send(new RemoveChannelMemberCommand(id, userId), cancellationToken)))
                .RequirePermission(ChatPermissions.Channels.View)
                .DescribeOperation("RemoveChannelMember", "Remove a member (admin) or leave the channel (self)");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Channels.RestoreChannel
{
    public static class RestoreChannelEndpoint
    {
        internal static RouteHandlerBuilder MapRestoreChannelEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/channels/{id:guid}/restore",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Empty(mediator.Send(new RestoreChannelCommand(id), cancellationToken)))
                .RequirePermission(ChatPermissions.Channels.ManageAll)
                .DescribeOperation("RestoreChannel", "Restore an archived channel (admin moderation)");
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Channels.UpdateChannel
{
    public static class UpdateChannelEndpoint
    {
        [SuppressMessage("Design", "CA1034", Justification = "Preserve the public nested request type for existing callers.")]
        public sealed record UpdateChannelBody(string Name, string? Description, bool IsPrivate);

        internal static RouteHandlerBuilder MapUpdateChannelEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPut("/channels/{id:guid}",
                static (
                    Guid id,
                    [FromBody] UpdateChannelBody body,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    var message = new UpdateChannelCommand(id, body.Name, body.Description, body.IsPrivate);
                    return HttpReply.Empty(mediator.Send(message, cancellationToken));
                })
                .RequirePermission(ChatPermissions.Channels.Create)
                .DescribeOperation(
                    "UpdateChannel",
                    "Rename / re-describe / re-privacy a named channel (channel admin only)");
    }
}
