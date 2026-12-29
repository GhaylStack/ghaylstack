using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Identity.Contracts.Authorization;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.AddUsersToGroup;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.CreateGroup;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.DeleteGroup;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.GetGroupById;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.GetGroupMembers;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.GetGroups;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.RemoveUserFromGroup;
using GhaylStack.Modules.Identity.Contracts.v1.Groups.UpdateGroup;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Identity.Features.v1.Groups.AddUsersToGroup
{
    public sealed record AddUsersRequest(IReadOnlyList<string> UserIds);

    public static class AddUsersToGroupEndpoint
    {
        public static RouteHandlerBuilder MapAddUsersToGroupEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/groups/{groupId:guid}/members",
                static (
                    Guid groupId,
                    IMediator mediator,
                    [FromBody] AddUsersRequest request,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new AddUsersToGroupCommand(groupId, request.UserIds), cancellationToken)))
                .RequirePermission(IdentityPermissions.Groups.ManageMembers)
                .DescribeOperation(
                    "AddUsersToGroup",
                    "Add users to a group",
                    "Add one or more users to a group. Returns count of added users and list of users already in the group.")
                .Reports<AddUsersToGroupResponse>(200, 401, 403, 404, 400);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Groups.CreateGroup
{
    public static class CreateGroupEndpoint
    {
        public static RouteHandlerBuilder MapCreateGroupEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/groups",
                static (
                    IMediator mediator,
                    [FromBody] CreateGroupCommand request,
                    CancellationToken cancellationToken) =>
                    HttpReply.Created(mediator.Send(request, cancellationToken),
                        static item => $"/api/v1/groups/{item.Id}"))
                .RequirePermission(IdentityPermissions.Groups.Create)
                .DescribeOperation(
                    "CreateGroup",
                    "Create a new group",
                    "Create a new group with optional role assignments.")
                .Reports<GroupDto>(201, 401, 403, 400);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Groups.DeleteGroup
{
    public static class DeleteGroupEndpoint
    {
        public static RouteHandlerBuilder MapDeleteGroupEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/groups/{id:guid}",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.NoContent(mediator.Send(new DeleteGroupCommand(id), cancellationToken)))
                .RequirePermission(IdentityPermissions.Groups.Delete)
                .DescribeOperation(
                    "DeleteGroup",
                    "Delete a group",
                    "Soft delete a group. System groups cannot be deleted.")
                .Reports(204, 401, 403);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Groups.GetGroupById
{
    public static class GetGroupByIdEndpoint
    {
        public static RouteHandlerBuilder MapGetGroupByIdEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/groups/{id:guid}",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new GetGroupByIdQuery(id), cancellationToken)))
                .RequirePermission(IdentityPermissions.Groups.View)
                .DescribeOperation(
                    "GetGroupById",
                    "Get group by ID",
                    "Retrieve a specific group by its ID including roles and member count.")
                .Reports<GroupDto>(200);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Groups.GetGroupMembers
{
    public static class GetGroupMembersEndpoint
    {
        public static RouteHandlerBuilder MapGetGroupMembersEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/groups/{groupId:guid}/members",
                static (Guid groupId, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new GetGroupMembersQuery(groupId), cancellationToken)))
                .RequirePermission(IdentityPermissions.Groups.View)
                .DescribeOperation(
                    "GetGroupMembers",
                    "Get members of a group",
                    "Retrieve all users that belong to a specific group.")
                .Reports<IEnumerable<GroupMemberDto>>(200, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Groups.GetGroups
{
    public static class GetGroupsEndpoint
    {
        public static RouteHandlerBuilder MapGetGroupsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/groups",
                static (IMediator mediator, string? search, CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new GetGroupsQuery(search), cancellationToken)))
                .RequirePermission(IdentityPermissions.Groups.View)
                .DescribeOperation(
                    "ListGroups",
                    "List all groups",
                    "Retrieve all groups for the current tenant with optional search filter.")
                .Reports<IEnumerable<GroupDto>>(200);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Groups.RemoveUserFromGroup
{
    public static class RemoveUserFromGroupEndpoint
    {
        public static RouteHandlerBuilder MapRemoveUserFromGroupEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/groups/{groupId:guid}/members/{userId}",
                static (Guid groupId, string userId, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.NoContent(mediator.Send(new RemoveUserFromGroupCommand(groupId, userId), cancellationToken)))
                .RequirePermission(IdentityPermissions.Groups.ManageMembers)
                .DescribeOperation(
                    "RemoveUserFromGroup",
                    "Remove a user from a group",
                    "Remove a specific user from a group.")
                .Reports(204, 401, 403);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Groups.UpdateGroup
{
    public sealed record UpdateGroupRequest(
        string Name,
        string? Description,
        bool IsDefault,
        IReadOnlyList<string>? RoleIds);

    public static class UpdateGroupEndpoint
    {
        public static RouteHandlerBuilder MapUpdateGroupEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPut("/groups/{id:guid}",
                static (
                    Guid id,
                    IMediator mediator,
                    [FromBody] UpdateGroupRequest request,
                    CancellationToken cancellationToken) =>
                {
                    var message = new UpdateGroupCommand(
                        id,
                        request.Name,
                        request.Description,
                        request.IsDefault,
                        request.RoleIds);
                    return HttpReply.Ok(mediator.Send(message, cancellationToken));
                })
                .RequirePermission(IdentityPermissions.Groups.Update)
                .DescribeOperation(
                    "UpdateGroup",
                    "Update a group",
                    "Update a group's name, description, default status, and role assignments.")
                .Reports<GroupDto>(200, 401, 403, 404, 400);
    }
}
