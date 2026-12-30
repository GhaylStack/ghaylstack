using System.Diagnostics;
using System.Net;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ActivityKind = GhaylStack.Modules.Auditing.Contracts.ActivityKind;

namespace GhaylStack.Modules.Identity.Services;

internal sealed class UserStatusService(
    UserManager<GhaylUser> userManager,
    IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
    ICurrentUser currentUser,
    IAuditClient auditClient) : IUserStatusService
{
    public Task DeleteAsync(string userId, CancellationToken cancellationToken = default) =>
        ToggleStatusAsync(false, userId, cancellationToken);

    public async Task ToggleStatusAsync(bool activateUser, string userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = AccountScope.RequireTenant(multiTenantContextAccessor.MultiTenantContext.TenantInfo?.Id);
        var caller = currentUser.GetUserId();
        if (caller == Guid.Empty || !currentUser.IsAuthenticated())
        {
            throw MissingActor();
        }

        if (currentUser.GetTenant() is { } claim && !string.Equals(claim, tenant, StringComparison.Ordinal))
        {
            throw AccountScope.InvalidTenant();
        }

        string actorId = caller.ToString("D");
        var users = AccountScope.Users(userManager, tenant);
        var actor = await users.SingleOrDefaultAsync(user => user.Id == actorId, cancellationToken)
            .ConfigureAwait(false) ?? throw MissingActor();
        var audit = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["actorId"] = actorId,
            ["targetUserId"] = userId,
            ["tenant"] = tenant,
            ["action"] = activateUser ? "activate" : "deactivate",
        };

        if (!actor.IsActive || !await userManager.IsInRoleAsync(actor, RoleConstants.Admin).ConfigureAwait(false))
        {
            await DenyAsync("ActorNotAdmin",
                new ForbiddenException().Localized<IdentityResources>("Identity.OnlyAdminsCanChangeStatus"))
                .ConfigureAwait(false);
        }

        var target = await users.SingleOrDefaultAsync(user => user.Id == userId, cancellationToken)
            .ConfigureAwait(false) ?? throw AccountScope.UserNotFound();
        if (!activateUser)
        {
            if (target.Id == actor.Id)
            {
                await DenyAsync("SelfDeactivationBlocked", AccountScope.CannotDeactivateSelf())
                    .ConfigureAwait(false);
            }

            if (await userManager.IsInRoleAsync(target, RoleConstants.Admin).ConfigureAwait(false))
            {
                await DenyAsync("AdminDeactivationBlocked", AccountScope.AdminsCannotBeDeactivated())
                    .ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var administrators = await userManager.GetUsersInRoleAsync(RoleConstants.Admin).ConfigureAwait(false);
            if (!administrators.Any(admin => admin.Id == actorId && admin.IsActive))
            {
                await DenyAsync("NoActiveAdmins", AccountScope.TenantMustHaveActiveAdmin())
                    .ConfigureAwait(false);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var previous = (target.IsActive, target.SecurityStamp, target.RefreshToken, target.RefreshTokenExpiryTime);
        bool hadPendingEvents = target.DomainEvents.Count != 0;
        if (activateUser)
        {
            target.Activate(actorId, tenant);
        }
        else
        {
            target.Deactivate(deactivatedBy: actorId, tenantId: tenant);
            target.RefreshToken = null;
            target.RefreshTokenExpiryTime = DateTime.UnixEpoch;
        }

        // The stamp update persists the status and token invalidation in the same Identity write.
        var result = !activateUser && userManager.SupportsUserSecurityStamp
            ? await userManager.UpdateSecurityStampAsync(target).ConfigureAwait(false)
            : await userManager.UpdateAsync(target).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            (target.IsActive, target.SecurityStamp, target.RefreshToken, target.RefreshTokenExpiryTime) = previous;
            if (!hadPendingEvents)
            {
                target.ClearDomainEvents();
            }

            throw AccountScope.ToggleStatusFailed();
        }

        try
        {
            await auditClient.WriteActivityAsync(ActivityKind.Command, "ToggleUserStatus", 204, 0,
                captured: BodyCapture.None, requestPreview: audit, responsePreview: new { outcome = "success" },
                severity: AuditSeverity.Information, source: "Identity", ct: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Persistence succeeded. Do not invite the client to repeat a committed command.
            Activity.Current?.AddEvent(new ActivityEvent("Identity.StatusAuditFailed"));
        }

        async Task DenyAsync(string reason, CustomException denial)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await auditClient.WriteSecurityAsync(SecurityAction.PolicyFailed, subjectId: actorId,
                    reasonCode: reason, claims: audit, severity: AuditSeverity.Warning, source: "Identity",
                    ct: cancellationToken).ConfigureAwait(false);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                Activity.Current?.AddEvent(new ActivityEvent("Identity.DenialAuditFailed"));
            }

            throw denial;
        }
    }

    private static CustomException MissingActor() =>
        new UnauthorizedException().Localized<SharedResources>("Error.NoCurrentUser");
}

internal static class AccountScope
{
    internal static string RequireTenant(string? tenantId) =>
        string.IsNullOrWhiteSpace(tenantId) ? throw InvalidTenant() : tenantId;

    internal static IQueryable<GhaylUser> Users(UserManager<GhaylUser> manager, string tenantId) =>
        manager.Users.Where(user => EF.Property<string>(user, "TenantId") == tenantId);

    internal static CustomException InvalidTenant() =>
        new UnauthorizedException().Localized<SharedResources>("Error.InvalidTenant");

    internal static CustomException UserNotFound() =>
        new NotFoundException().Localized<IdentityResources>("Identity.UserNotFound");

    private static CustomException Rejected(string key) =>
        new(key, errors: null, HttpStatusCode.BadRequest);

    internal static CustomException AdminsCannotBeDeactivated() =>
        Rejected("Identity.AdminsCannotBeDeactivated").Localized<IdentityResources>("Identity.AdminsCannotBeDeactivated");

    internal static CustomException CannotDeactivateSelf() =>
        Rejected("Identity.CannotDeactivateSelf").Localized<IdentityResources>("Identity.CannotDeactivateSelf");

    internal static CustomException EmailAlreadyConfirmed(string address) =>
        Rejected("Identity.EmailAlreadyConfirmed").Localized<IdentityResources>("Identity.EmailAlreadyConfirmed", address);

    internal static CustomException EmailClaimRequired() =>
        Rejected("Identity.EmailClaimRequired").Localized<IdentityResources>("Identity.EmailClaimRequired");

    internal static CustomException EmailConfirmationError() =>
        Rejected("Identity.EmailConfirmationError").Localized<IdentityResources>("Identity.EmailConfirmationError");

    internal static CustomException EmailConfirmationFailedFor(string address) =>
        Rejected("Identity.EmailConfirmationFailedFor").Localized<IdentityResources>("Identity.EmailConfirmationFailedFor", address);

    internal static CustomException EmailConfirmationFailedWithErrors(string address, string details) =>
        Rejected("Identity.EmailConfirmationFailedWithErrors").Localized<IdentityResources>("Identity.EmailConfirmationFailedWithErrors", address, details);

    internal static CustomException ErrorResettingPassword() =>
        Rejected("Identity.ErrorResettingPassword").Localized<IdentityResources>("Identity.ErrorResettingPassword");

    internal static CustomException FailedToChangePassword() =>
        Rejected("Identity.FailedToChangePassword").Localized<IdentityResources>("Identity.FailedToChangePassword");

    internal static CustomException FailedToCreateUserFromPrincipal() =>
        Rejected("Identity.FailedToCreateUserFromPrincipal").Localized<IdentityResources>("Identity.FailedToCreateUserFromPrincipal");

    internal static CustomException PasswordsDoNotMatch() =>
        Rejected("Identity.PasswordsDoNotMatch").Localized<IdentityResources>("Identity.PasswordsDoNotMatch");

    internal static CustomException PhoneConfirmationError() =>
        Rejected("Identity.PhoneConfirmationError").Localized<IdentityResources>("Identity.PhoneConfirmationError");

    internal static CustomException PhoneConfirmationFailedFor(string phone) =>
        Rejected("Identity.PhoneConfirmationFailedFor").Localized<IdentityResources>("Identity.PhoneConfirmationFailedFor", phone);

    internal static CustomException ProfileImageUrlNotAllowed() =>
        Rejected("Identity.ProfileImageUrlNotAllowed").Localized<IdentityResources>("Identity.ProfileImageUrlNotAllowed");

    internal static CustomException TenantMustHaveActiveAdmin() =>
        Rejected("Identity.TenantMustHaveActiveAdmin").Localized<IdentityResources>("Identity.TenantMustHaveActiveAdmin");

    internal static CustomException ToggleStatusFailed() =>
        Rejected("Identity.ToggleStatusFailed").Localized<IdentityResources>("Identity.ToggleStatusFailed");

    internal static CustomException UnableToRegisterUser() =>
        Rejected("Identity.UnableToRegisterUser").Localized<IdentityResources>("Identity.UnableToRegisterUser");

    internal static CustomException UpdateProfileFailed() =>
        Rejected("Identity.UpdateProfileFailed").Localized<IdentityResources>("Identity.UpdateProfileFailed");

    internal static CustomException UpdateProfileImageFailed() =>
        Rejected("Identity.UpdateProfileImageFailed").Localized<IdentityResources>("Identity.UpdateProfileImageFailed");
}
