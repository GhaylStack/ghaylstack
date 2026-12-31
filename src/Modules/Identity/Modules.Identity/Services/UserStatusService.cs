using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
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
using Microsoft.AspNetCore.Http;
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
    private const string Admin = "Admin";

    public Task DeleteAsync(string userId, CancellationToken cancellationToken = default) =>
        ToggleStatusAsync(false, userId, cancellationToken);

    public async Task ToggleStatusAsync(bool activateUser, string userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = IdentifyCaller(userId, activateUser);
        var accounts = AccountScope.Users(userManager, request.Tenant);
        var actor = await accounts.SingleOrDefaultAsync(user => user.Id == request.ActorId, cancellationToken)
            ?? throw NoCurrentUser();

        if (!actor.IsActive || !await userManager.IsInRoleAsync(actor, Admin))
        {
            throw await DenialAsync(request, Denial.ActorNotAdmin, cancellationToken);
        }

        var target = await accounts.SingleOrDefaultAsync(user => user.Id == userId, cancellationToken)
            ?? throw new NotFoundException("Resource not found.")
                .Localized<IdentityResources>("Identity.UserNotFound");
        if (!activateUser)
        {
            await CheckDeactivationAsync(request, target, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        await PersistAsync(request, target);
        await ReportSuccessAsync(request, cancellationToken);
    }

    private StatusRequest IdentifyCaller(string targetId, bool activate)
    {
        string tenant = AccountScope.RequireTenant(multiTenantContextAccessor.MultiTenantContext?.TenantInfo?.Id);
        if (!currentUser.IsAuthenticated())
        {
            throw NoCurrentUser();
        }

        Guid actor = currentUser.GetUserId();
        if (actor == Guid.Empty)
        {
            throw NoCurrentUser();
        }

        if (currentUser.GetTenant() is { } claim && !string.Equals(tenant, claim, StringComparison.Ordinal))
        {
            throw new UnauthorizedException("Authentication failed.")
                .Localized<SharedResources>("Error.InvalidTenant");
        }

        return new StatusRequest(actor.ToString("D"), targetId, tenant, activate);
    }

    private static CustomException NoCurrentUser() =>
        new UnauthorizedException("Authentication failed.").Localized<SharedResources>("Error.NoCurrentUser");

    private async Task CheckDeactivationAsync(StatusRequest request, GhaylUser target, CancellationToken ct)
    {
        if (string.Equals(request.ActorId, target.Id, StringComparison.Ordinal))
        {
            throw await DenialAsync(request, Denial.SelfDeactivationBlocked, ct);
        }

        if (await userManager.IsInRoleAsync(target, Admin))
        {
            throw await DenialAsync(request, Denial.AdminDeactivationBlocked, ct);
        }

        ct.ThrowIfCancellationRequested();
        var roster = await userManager.GetUsersInRoleAsync(Admin);
        if (!roster.Any(member => member.IsActive && member.Id == request.ActorId))
        {
            throw await DenialAsync(request, Denial.NoActiveAdmins, ct);
        }
    }

    private async Task PersistAsync(StatusRequest request, GhaylUser target)
    {
        bool active = target.IsActive;
        string? stamp = target.SecurityStamp;
        var token = target.RefreshToken;
        var expires = target.RefreshTokenExpiryTime;
        bool hadEvents = target.DomainEvents.Count != 0;

        if (request.Activate != active)
        {
            if (request.Activate)
            {
                target.Activate(request.ActorId, request.Tenant);
            }
            else
            {
                target.Deactivate(request.ActorId, tenantId: request.Tenant);
            }
        }

        if (!request.Activate)
        {
            target.RefreshToken = null;
            target.RefreshTokenExpiryTime = DateTime.UnixEpoch;
        }

        var result = !request.Activate && userManager.SupportsUserSecurityStamp
            ? await userManager.UpdateSecurityStampAsync(target)
            : await userManager.UpdateAsync(target);
        if (result.Succeeded)
        {
            return;
        }

        target.IsActive = active;
        target.SecurityStamp = stamp;
        target.RefreshToken = token;
        target.RefreshTokenExpiryTime = expires;
        if (!hadEvents)
        {
            target.ClearDomainEvents();
        }

        throw AccountScope.ToggleStatusFailed();
    }

    private enum Denial
    {
        ActorNotAdmin,
        SelfDeactivationBlocked,
        AdminDeactivationBlocked,
        NoActiveAdmins
    }

    private readonly record struct StatusRequest(string ActorId, string TargetId, string Tenant, bool Activate)
    {
        internal Dictionary<string, object?> Metadata() => new(4, StringComparer.Ordinal)
        {
            ["actorId"] = ActorId,
            ["targetUserId"] = TargetId,
            ["tenant"] = Tenant,
            ["action"] = Activate ? "activate" : "deactivate"
        };
    }

    private async Task<Exception> DenialAsync(StatusRequest request, Denial reason, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            await auditClient.WriteSecurityAsync(
                action: SecurityAction.PolicyFailed,
                subjectId: request.ActorId,
                reasonCode: reason.ToString(),
                claims: request.Metadata(),
                severity: AuditSeverity.Warning,
                source: "Identity",
                ct: ct);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Activity.Current?.AddEvent(new ActivityEvent("Identity.DenialAuditFailed"));
        }

        ct.ThrowIfCancellationRequested();
        return reason switch
        {
            Denial.ActorNotAdmin => new ForbiddenException("Unauthorized access.")
                .Localized<IdentityResources>("Identity.OnlyAdminsCanChangeStatus"),
            Denial.SelfDeactivationBlocked => AccountScope.CannotDeactivateSelf(),
            Denial.AdminDeactivationBlocked => AccountScope.AdminsCannotBeDeactivated(),
            Denial.NoActiveAdmins => AccountScope.TenantMustHaveActiveAdmin(),
            _ => throw new ArgumentOutOfRangeException(nameof(reason))
        };
    }

    private async Task ReportSuccessAsync(StatusRequest request, CancellationToken ct)
    {
        try
        {
            await auditClient.WriteActivityAsync(
                kind: ActivityKind.Command,
                name: "ToggleUserStatus",
                statusCode: StatusCodes.Status204NoContent,
                durationMs: 0,
                captured: BodyCapture.None,
                requestSize: 0,
                responseSize: 0,
                requestPreview: request.Metadata(),
                responsePreview: new Dictionary<string, object?> { ["outcome"] = "success" },
                severity: AuditSeverity.Information,
                source: "Identity",
                ct: ct);
        }
        catch (Exception)
        {
            // Persistence succeeded. A delivery failure must not invite a second write.
            Activity.Current?.AddEvent(new ActivityEvent("Identity.StatusAuditFailed"));
        }
    }
}

internal static class AccountScope
{
    internal static string RequireTenant(string? tenantId) =>
        string.IsNullOrWhiteSpace(tenantId)
            ? throw new UnauthorizedException("Authentication failed.")
                .Localized<SharedResources>("Error.InvalidTenant")
            : tenantId;

    internal static IQueryable<GhaylUser> Users(UserManager<GhaylUser> manager, string tenantId)
    {
        string tenant = RequireTenant(tenantId);
        return manager.Users.Where(user => EF.Property<string>(user, "TenantId") == tenant);
    }

    internal static CustomException AdminsCannotBeDeactivated() =>
        new CustomException("Identity.AdminsCannotBeDeactivated", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.AdminsCannotBeDeactivated");

    internal static CustomException CannotDeactivateSelf() =>
        new CustomException("Identity.CannotDeactivateSelf", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.CannotDeactivateSelf");

    internal static CustomException TenantMustHaveActiveAdmin() =>
        new CustomException("Identity.TenantMustHaveActiveAdmin", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.TenantMustHaveActiveAdmin");

    internal static CustomException ToggleStatusFailed() =>
        new CustomException("Identity.ToggleStatusFailed", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.ToggleStatusFailed");

    internal static CustomException PasswordsDoNotMatch() =>
        new CustomException("Identity.PasswordsDoNotMatch", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.PasswordsDoNotMatch");

    internal static CustomException ErrorResettingPassword() =>
        new CustomException("Identity.ErrorResettingPassword", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.ErrorResettingPassword");

    internal static CustomException FailedToChangePassword() =>
        new CustomException("Identity.FailedToChangePassword", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.FailedToChangePassword");

    internal static CustomException EmailClaimRequired() =>
        new CustomException("Identity.EmailClaimRequired", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.EmailClaimRequired");

    internal static CustomException EmailConfirmationError() =>
        new CustomException("Identity.EmailConfirmationError", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.EmailConfirmationError");

    internal static CustomException FailedToCreateUserFromPrincipal() =>
        new CustomException("Identity.FailedToCreateUserFromPrincipal", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.FailedToCreateUserFromPrincipal");

    internal static CustomException PhoneConfirmationError() =>
        new CustomException("Identity.PhoneConfirmationError", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.PhoneConfirmationError");

    internal static CustomException ProfileImageUrlNotAllowed() =>
        new CustomException("Identity.ProfileImageUrlNotAllowed", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.ProfileImageUrlNotAllowed");

    internal static CustomException UnableToRegisterUser() =>
        new CustomException("Identity.UnableToRegisterUser", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.UnableToRegisterUser");

    internal static CustomException UpdateProfileFailed() =>
        new CustomException("Identity.UpdateProfileFailed", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.UpdateProfileFailed");

    internal static CustomException UpdateProfileImageFailed() =>
        new CustomException("Identity.UpdateProfileImageFailed", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.UpdateProfileImageFailed");

    internal static CustomException EmailAlreadyConfirmed(string address) =>
        new CustomException("Identity.EmailAlreadyConfirmed", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.EmailAlreadyConfirmed", address);

    internal static CustomException EmailConfirmationFailedWithErrors(string address, string details) =>
        new CustomException("Identity.EmailConfirmationFailedWithErrors", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.EmailConfirmationFailedWithErrors", address, details);

    internal static CustomException PhoneConfirmationFailedFor(string phone) =>
        new CustomException("Identity.PhoneConfirmationFailedFor", [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>("Identity.PhoneConfirmationFailedFor", phone);
}
