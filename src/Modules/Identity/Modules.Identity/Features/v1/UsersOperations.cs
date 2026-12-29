using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Framework.Web.Frontend;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Identity.Contracts.Authorization;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Users.AdminConfirmEmail;
using GhaylStack.Modules.Identity.Contracts.v1.Users.AssignUserRoles;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ChangePassword;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ConfirmEmail;
using GhaylStack.Modules.Identity.Contracts.v1.Users.DeleteUser;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ForgotPassword;
using GhaylStack.Modules.Identity.Contracts.v1.Users.GetUser;
using GhaylStack.Modules.Identity.Contracts.v1.Users.GetUserGroups;
using GhaylStack.Modules.Identity.Contracts.v1.Users.GetUserPermissions;
using GhaylStack.Modules.Identity.Contracts.v1.Users.GetUserProfile;
using GhaylStack.Modules.Identity.Contracts.v1.Users.GetUserRoles;
using GhaylStack.Modules.Identity.Contracts.v1.Users.GetUsers;
using GhaylStack.Modules.Identity.Contracts.v1.Users.RegisterUser;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ResendConfirmationEmail;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ResetPassword;
using GhaylStack.Modules.Identity.Contracts.v1.Users.SearchUsers;
using GhaylStack.Modules.Identity.Contracts.v1.Users.SetProfileImage;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ToggleUserStatus;
using GhaylStack.Modules.Identity.Contracts.v1.Users.UpdateUser;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;

namespace GhaylStack.Modules.Identity.Features.v1.Users.AdminConfirmEmail
{
    public static class AdminConfirmEmailEndpoint
    {
        internal static RouteHandlerBuilder MapAdminConfirmEmailEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/users/{id:guid}/confirm-email",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.NoContent(mediator.Send(new AdminConfirmEmailCommand(id.ToString("D")), cancellationToken)))
                .RequirePermission(IdentityPermissions.Users.ConfirmEmail)
                .DescribeOperation(
                    "AdminConfirmEmail",
                    "Confirm a user's email (admin)",
                    "Marks another user's email address as confirmed without a confirmation token.")
                .Reports(204, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.AssignUserRoles
{
    public static class AssignUserRolesEndpoint
    {
        internal static RouteHandlerBuilder MapAssignUserRolesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/users/{id:guid}/roles",
                static async Task<Results<Ok<string>, BadRequest>> (
                    string id,
                    AssignUserRolesCommand command,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    if (!string.Equals(id, command.UserId, StringComparison.Ordinal))
                    {
                        return TypedResults.BadRequest();
                    }
                    return TypedResults.Ok(await mediator.Send(command, cancellationToken).ConfigureAwait(false));
                })
                .RequirePermission(IdentityPermissions.Users.ManageRoles)
                .DescribeOperation("AssignUserRoles", "Assign roles to user", "Assign one or more roles to a user.")
                .Reports<string>(200, 401, 403, 400);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.ChangePassword
{
    public static class ChangePasswordEndpoint
    {
        internal static RouteHandlerBuilder MapChangePasswordEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/change-password",
                static (
                    [FromBody] ChangePasswordCommand command,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(command, cancellationToken)))
                .RequireAuthorization()
                .DescribeOperation("ChangePassword", "Change password", "Change the current user's password.")
                .Reports(200, 401, 400);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.ConfirmEmail
{
    public static class ConfirmEmailEndpoint
    {
        internal static RouteHandlerBuilder MapConfirmEmailEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/confirm-email",
                static (
                    string userId,
                    string code,
                    string tenant,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new ConfirmEmailCommand(userId, code, tenant), cancellationToken)))
                .AllowAnonymous()
                .DescribeOperation("ConfirmEmail", "Confirm user email", "Confirm a user's email address.")
                .Reports(200);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.DeleteUser
{
    public static class DeleteUserEndpoint
    {
        internal static RouteHandlerBuilder MapDeleteUserEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/users/{id:guid}",
                static (string id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.NoContent(mediator.Send(new DeleteUserCommand(id), cancellationToken)))
                .RequirePermission(IdentityPermissions.Users.Delete)
                .DescribeOperation("DeleteUser", "Delete user", "Delete a user by unique identifier.")
                .Reports(204, 401, 403);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.ForgotPassword
{
    public static class ForgotPasswordEndpoint
    {
        internal static RouteHandlerBuilder MapForgotPasswordEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/forgot-password",
                static (
                    HttpRequest request,
                    [FromHeader] string tenant,
                    [FromBody] ForgotPasswordCommand command,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(command, cancellationToken)))
                .AllowAnonymous()
                .DescribeOperation(
                    "RequestPasswordReset",
                    "Request password reset",
                    "Generate a password reset token and send it via email.")
                .Reports(200);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.GetUserById
{
    public static class GetUserByIdEndpoint
    {
        internal static RouteHandlerBuilder MapGetUserByIdEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/users/{id:guid}",
                static (string id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new GetUserQuery(id), cancellationToken)))
                .RequirePermission(IdentityPermissions.Users.View)
                .DescribeOperation(
                    "GetUser",
                    "Get user by ID",
                    "Retrieve a user's profile details by unique user identifier.")
                .Reports<UserDto>(200, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.GetUserGroups
{
    public static class GetUserGroupsEndpoint
    {
        public static RouteHandlerBuilder MapGetUserGroupsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/users/{userId}/groups",
                static (string userId, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new GetUserGroupsQuery(userId), cancellationToken)))
                .RequirePermission(IdentityPermissions.Groups.View)
                .DescribeOperation(
                    "GetUserGroups",
                    "Get groups for a user",
                    "Retrieve all groups that a specific user belongs to.")
                .Reports<IEnumerable<GroupDto>>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.GetUserPermissions
{
    public static class GetUserPermissionsEndpoint
    {
        internal static RouteHandlerBuilder MapGetCurrentUserPermissionsEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/permissions",
                static (ClaimsPrincipal user, IMediator mediator, CancellationToken cancellationToken) =>
                {
                    var message = new GetCurrentUserPermissionsQuery(ProfileInput.Subject(user));
                    return HttpReply.Ok(mediator.Send(message, cancellationToken));
                })
                .DescribeOperation(
                    "GetCurrentUserPermissions",
                    "Get current user permissions",
                    "Retrieve permissions for the authenticated user. Requires authentication only — every signed-in user can read their own grants.")
                .Reports<IEnumerable<string>>(200, 401);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.GetUserProfile
{
    public static class GetUserProfileEndpoint
    {
        internal static RouteHandlerBuilder MapGetMeEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/profile",
                static async (
                    ClaimsPrincipal user,
                    HttpResponse response,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    var message = new GetCurrentUserProfileQuery(ProfileInput.Subject(user));
                    var profile = await mediator.Send(message, cancellationToken).ConfigureAwait(false);
                    response.Headers.ETag = $"\"{profile.ProfileVersion}\"";
                    return TypedResults.Ok(profile);
                })
                .RequireAuthorization()
                .DescribeOperation(
                    "GetCurrentUserProfile",
                    "Get current user profile",
                    "Retrieve the authenticated user's profile from the access token. The response carries a strong ETag — echo it in If-Match on PUT /identity/profile to reject a lost update.")
                .Reports<UserDto>(200, 401);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.GetUserRoles
{
    public static class GetUserRolesEndpoint
    {
        internal static RouteHandlerBuilder MapGetUserRolesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/users/{id:guid}/roles",
                static (string id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new GetUserRolesQuery(id), cancellationToken)))
                .RequirePermission(IdentityPermissions.Users.View)
                .DescribeOperation("GetUserRoles", "Get user roles", "Retrieve the roles assigned to a specific user.")
                .Reports<IEnumerable<UserRoleDto>>(200, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.GetUsers
{
    public static class GetUsersListEndpoint
    {
        internal static RouteHandlerBuilder MapGetUsersListEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/users",
                static (CancellationToken cancellationToken, IMediator mediator) =>
                    HttpReply.Ok(mediator.Send(new GetUsersQuery(), cancellationToken)))
                .RequirePermission(IdentityPermissions.Users.View)
                .DescribeOperation("ListUsers", "List users", "Retrieve a list of users for the current tenant.")
                .Reports<IEnumerable<UserDto>>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.RegisterUser
{
    public static class RegisterUserEndpoint
    {
        internal static RouteHandlerBuilder MapRegisterUserEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/register",
                static (
                    RegisterUserCommand command,
                    IFrontendOriginResolver originResolver,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    command.Origin = originResolver.ResolveDefault();
                    return HttpReply.Created(mediator.Send(command, cancellationToken),
                        static item => $"/api/v1/identity/users/{item.UserId}");
                })
                .RequirePermission(IdentityPermissions.Users.Create)
                .WithIdempotency()
                .DescribeOperation("RegisterUser", "Register user", "Create a new user account.")
                .Reports<RegisterUserResponse>(201, 401, 403, 400);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.ResendConfirmationEmail
{
    public static class ResendConfirmationEmailEndpoint
    {
        internal static RouteHandlerBuilder MapResendConfirmationEmailEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/users/{id:guid}/resend-confirmation-email",
                static (
                    Guid id,
                    IFrontendOriginResolver originResolver,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    var message = new ResendConfirmationEmailCommand(
                        id.ToString("D"),
                        originResolver.ResolveDefault());
                    return HttpReply.NoContent(mediator.Send(message, cancellationToken));
                })
                .RequirePermission(IdentityPermissions.Users.ConfirmEmail)
                .DescribeOperation(
                    "ResendConfirmationEmail",
                    "Resend a user's email confirmation (admin)",
                    "Re-sends the email-confirmation link to a user who has not confirmed their address yet.")
                .Reports(204, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.ResetPassword
{
    public static class ResetPasswordEndpoint
    {
        internal static RouteHandlerBuilder MapResetPasswordEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/reset-password",
                static (
                    [FromBody] ResetPasswordCommand command,
                    [FromHeader] string tenant,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(command, cancellationToken)))
                .AllowAnonymous()
                .DescribeOperation(
                    "ResetPassword",
                    "Reset password",
                    "Reset the user's password using the provided verification token.")
                .Reports(200);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.SearchUsers
{
    public static class SearchUsersEndpoint
    {
        internal static RouteHandlerBuilder MapSearchUsersEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/users/search",
                static (
                    [AsParameters] SearchUsersQuery query,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(query, cancellationToken)))
                .RequirePermission(IdentityPermissions.Users.View)
                .DescribeOperation(
                    "SearchUsers",
                    "Search users with pagination",
                    "Search and filter users with server-side pagination, sorting, and filtering by status, email confirmation, and role.")
                .Reports<PagedResponse<UserDto>>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.SelfRegistration
{
    public static class SelfRegisterUserEndpoint
    {
        internal static RouteHandlerBuilder MapSelfRegisterUserEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/self-register",
                static (
                    RegisterUserCommand command,
                    [FromHeader] string tenant,
                    IFrontendOriginResolver originResolver,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    command.Origin = originResolver.ResolveForCurrentRequest();
                    return HttpReply.Created(mediator.Send(command, cancellationToken),
                        static item => $"/api/v1/identity/users/{item.UserId}");
                })
                .AllowAnonymous()
                .DescribeOperation(
                    "SelfRegisterUser",
                    "Self register user",
                    "Allow a user to self-register. Anonymous; tenant identified via the tenant header.")
                .Reports<RegisterUserResponse>(201, 400);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.SetProfileImage
{
    public static class SetProfileImageEndpoint
    {
        internal static RouteHandlerBuilder MapSetProfileImageEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPut("/profile/image",
                static (SetProfileImageCommand command, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Empty(mediator.Send(command, ct)))
                .RequireAuthorization()
                .DescribeOperation(
                    "SetProfileImage",
                    "Set the authenticated user's avatar URL",
                    "Persists a durable image URL on the current user's profile. Typically called after the Files module's presigned-upload flow returns a publicUrl. Pass a null/empty body to clear.")
                .Reports(204, 401, 400);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.ToggleUserStatus
{
    public static class ToggleUserStatusEndpoint
    {
        internal static RouteHandlerBuilder MapToggleUserStatusEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPatch("/users/{id:guid}",
                static async Task<Results<NoContent, BadRequest>> (
                    string id,
                    [FromBody] ToggleUserStatusCommand command,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    if (string.IsNullOrWhiteSpace(command.UserId))
                    {
                        command.UserId = id;
                    }
                    if (!string.Equals(id, command.UserId, StringComparison.Ordinal))
                    {
                        return TypedResults.BadRequest();
                    }
                    await mediator.Send(command, cancellationToken).ConfigureAwait(false);
                    return TypedResults.NoContent();
                })
                .RequirePermission(IdentityPermissions.Users.Update)
                .DescribeOperation("ToggleUserStatus", "Toggle user status", "Activate or deactivate a user account.")
                .Reports(204, 401, 403, 400);
    }
}

namespace GhaylStack.Modules.Identity.Features.v1.Users.UpdateUser
{
    public static class UpdateUserEndpoint
    {
        internal static RouteHandlerBuilder MapUpdateUserEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPut("/profile",
                static async (
                    [FromBody] UpdateUserCommand request,
                    ClaimsPrincipal user,
                    HttpRequest httpRequest,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    request.Id = ProfileInput.Subject(user);
                    request.ExpectedConcurrencyStamps = ProfileInput.ExpectedVersions(httpRequest.Headers);
                    await mediator.Send(request, cancellationToken).ConfigureAwait(false);
                    return TypedResults.Ok();
                })
                .RequireAuthorization()
                .DescribeOperation(
                    "UpdateUserProfile",
                    "Update user profile",
                    "Update profile details for the authenticated user. Any signed-in user may edit their own profile; no admin permission required. Echo the ETag from GET /identity/profile in If-Match and a stale full-representation update is rejected with 412 instead of silently overwriting a concurrent change.")
                .Reports(200, 401, 400, 412);
    }
}
