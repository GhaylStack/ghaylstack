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
            ?? throw AccountScope.UserNotFound();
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
            throw AccountScope.InvalidTenant();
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
        string.IsNullOrWhiteSpace(tenantId) ? throw InvalidTenant() : tenantId;

    internal static IQueryable<GhaylUser> Users(UserManager<GhaylUser> manager, string tenantId)
    {
        string tenant = RequireTenant(tenantId);
        return manager.Users.Where(user => EF.Property<string>(user, "TenantId") == tenant);
    }

    internal static CustomException InvalidTenant() =>
        new UnauthorizedException("Authentication failed.").Localized<SharedResources>("Error.InvalidTenant");

    internal static CustomException UserNotFound() =>
        new NotFoundException("Resource not found.").Localized<IdentityResources>("Identity.UserNotFound");

    internal static CustomException AdminsCannotBeDeactivated() => BadRequest(nameof(AdminsCannotBeDeactivated));

    internal static CustomException CannotDeactivateSelf() => BadRequest(nameof(CannotDeactivateSelf));

    internal static CustomException TenantMustHaveActiveAdmin() => BadRequest(nameof(TenantMustHaveActiveAdmin));

    internal static CustomException ToggleStatusFailed() => BadRequest(nameof(ToggleStatusFailed));

    internal static CustomException PasswordsDoNotMatch() => BadRequest(nameof(PasswordsDoNotMatch));

    internal static CustomException ErrorResettingPassword() => BadRequest(nameof(ErrorResettingPassword));

    internal static CustomException FailedToChangePassword() => BadRequest(nameof(FailedToChangePassword));

    internal static CustomException EmailClaimRequired() => BadRequest(nameof(EmailClaimRequired));

    internal static CustomException EmailConfirmationError() => BadRequest(nameof(EmailConfirmationError));

    internal static CustomException FailedToCreateUserFromPrincipal() => BadRequest(nameof(FailedToCreateUserFromPrincipal));

    internal static CustomException PhoneConfirmationError() => BadRequest(nameof(PhoneConfirmationError));

    internal static CustomException ProfileImageUrlNotAllowed() => BadRequest(nameof(ProfileImageUrlNotAllowed));

    internal static CustomException UnableToRegisterUser() => BadRequest(nameof(UnableToRegisterUser));

    internal static CustomException UpdateProfileFailed() => BadRequest(nameof(UpdateProfileFailed));

    internal static CustomException UpdateProfileImageFailed() => BadRequest(nameof(UpdateProfileImageFailed));

    internal static CustomException EmailAlreadyConfirmed(string address) =>
        BadRequest(nameof(EmailAlreadyConfirmed), address);

    internal static CustomException EmailConfirmationFailedWithErrors(string address, string details) =>
        BadRequest(nameof(EmailConfirmationFailedWithErrors), address, details);

    internal static CustomException PhoneConfirmationFailedFor(string phone) =>
        BadRequest(nameof(PhoneConfirmationFailedFor), phone);

    private static CustomException BadRequest(string key, params object[] arguments)
    {
        string message = $"Identity.{key}";
        return new CustomException(message, [], HttpStatusCode.BadRequest)
            .Localized<IdentityResources>(message, arguments);
    }
}
