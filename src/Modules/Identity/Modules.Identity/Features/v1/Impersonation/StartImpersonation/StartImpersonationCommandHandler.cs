using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.StartImpersonation;
using GhaylStack.Modules.Identity.Localization;
using Mediator;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Features.v1.Impersonation.StartImpersonation;

public sealed class StartImpersonationCommandHandler(
    IIdentityService identityService,
    ITokenService tokenService,
    ISecurityAudit securityAudit,
    ICurrentUser currentUser,
    IRequestContext requestContext,
    IImpersonationGrantService grantService,
    TimeProvider timeProvider,
    ILogger<StartImpersonationCommandHandler> logger)
    : ICommandHandler<StartImpersonationCommand, ImpersonationResponse>
{
    private static readonly Action<ILogger, Exception?> Started =
        LoggerMessage.Define(LogLevel.Warning, new EventId(1, "ImpersonationStarted"),
            "An impersonation session started. Details were recorded in the security audit.");

    private static readonly Action<ILogger, Exception?> CleanupFailed =
        LoggerMessage.Define(LogLevel.Error, new EventId(2, "ImpersonationCleanupFailed"),
            "The security audit failed and closing the new impersonation grant could not be confirmed.");

    public async ValueTask<ImpersonationResponse> Handle(
        StartImpersonationCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var (actor, home) = RequireActor();
        ValidateRequest(request);
        if (home != request.TargetTenantId && home != MultitenancyConstants.Root.Id)
        {
            throw new ForbiddenException("Identity.CrossTenantImpersonationRestricted")
                .Localized<IdentityResources>("Identity.CrossTenantImpersonationRestricted");
        }

        PreventSelf(actor, home, request.TargetUserId, request.TargetTenantId);
        var target = await identityService.BuildClaimsForUserAsync(
            request.TargetUserId, request.TargetTenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Identity.TargetUserNotFound")
                .Localized<IdentityResources>("Identity.TargetUserNotFound");
        PreventSelf(actor, home, target.Subject, request.TargetTenantId);

        string actorId = actor.ToString("D");
        string jti = Guid.NewGuid().ToString("N");
        var claims = TargetClaims(request, target.Subject, target.Claims);
        claims.Add(new Claim(JwtRegisteredClaimNames.Jti, jti));
        claims.Add(new Claim(ClaimConstants.ActorSubject, actorId));
        claims.Add(new Claim(ClaimConstants.ActorTenant, home));

        var start = timeProvider.GetUtcNow().UtcDateTime;
        TimeSpan? lifetime = request.DurationMinutes is int minutes ? TimeSpan.FromMinutes(minutes) : null;
        var issued = await tokenService.IssueAccessOnlyAsync(target.Subject, claims, lifetime, cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(issued.AccessToken) || issued.ExpiresAtUtc <= timeProvider.GetUtcNow().UtcDateTime)
        {
            throw new UnauthorizedException();
        }

        var grant = new CreateGrantInput(
            jti, actorId, currentUser.Name, home,
            target.Subject, TargetName(claims), request.TargetTenantId, request.Reason ?? string.Empty,
            start, issued.ExpiresAtUtc, requestContext.ClientId, requestContext.IpAddress, requestContext.UserAgent);
        await grantService.CreateAsync(grant, cancellationToken).ConfigureAwait(false);
        await AuditAsync(grant, cancellationToken).ConfigureAwait(false);
        Started(logger, null);

        return new ImpersonationResponse(
            issued.AccessToken, issued.ExpiresAtUtc, actorId, home, target.Subject, request.TargetTenantId);
    }

    private (Guid Actor, string Home) RequireActor()
    {
        if (!currentUser.IsAuthenticated())
        {
            throw new UnauthorizedException();
        }

        Guid actor;
        try
        {
            actor = currentUser.GetUserId();
        }
        catch (FormatException)
        {
            throw new UnauthorizedException();
        }

        if (actor == Guid.Empty)
        {
            throw new UnauthorizedException();
        }

        string? home = currentUser.GetTenant();
        if (string.IsNullOrWhiteSpace(home))
        {
            throw new UnauthorizedException("Error.InvalidTenant")
                .Localized<SharedResources>("Error.InvalidTenant");
        }

        var claims = currentUser.GetUserClaims()?.ToArray() ?? [];
        if (claims.Any(claim => claim.Type.Equals(ClaimConstants.ActorSubject, StringComparison.OrdinalIgnoreCase)
            || claim.Type.Equals(ClaimConstants.ActorTenant, StringComparison.OrdinalIgnoreCase)))
        {
            throw BadRequest().Localized<IdentityResources>("Identity.EndImpersonationFirst");
        }

        var signed = TokenBindings.Read(claims);
        if (signed is null || (signed.Tenant is not null && signed.Tenant != home)
            || (signed.Subject is not null && (!Guid.TryParse(signed.Subject, out Guid subject) || subject != actor)))
        {
            throw new UnauthorizedException();
        }

        return (actor, home);
    }

    private static void ValidateRequest(StartImpersonationCommand request)
    {
        if (string.IsNullOrWhiteSpace(request.TargetUserId))
        {
            throw BadRequest().Localized<SharedResources>("Validation.UserIdRequired");
        }

        if (string.IsNullOrWhiteSpace(request.TargetTenantId))
        {
            throw BadRequest().Localized<SharedResources>("Validation.TenantRequired");
        }

        if (request.DurationMinutes is < 1 or > 60)
        {
            throw BadRequest().Localized<SharedResources>("Validation.ImpersonationDurationRange", 60);
        }

        if (request.Reason is { Length: > 500 })
        {
            throw BadRequest().Localized<SharedResources>("Validation.ReasonMaxLength");
        }
    }

    private static CustomException BadRequest() =>
        new("Error.BadRequest", errors: null, statusCode: HttpStatusCode.BadRequest);

    private static void PreventSelf(Guid actor, string home, string subject, string tenant)
    {
        if (home == tenant && Guid.TryParse(subject, out Guid user) && actor == user)
        {
            throw BadRequest().Localized<IdentityResources>("Identity.CannotImpersonateYourself");
        }
    }

    private static List<Claim> TargetClaims(
        StartImpersonationCommand request, string subject, IEnumerable<Claim> projected)
    {
        if (subject != request.TargetUserId || projected is null)
        {
            throw new UnauthorizedException();
        }

        var claims = projected.Where(claim => claim.Type != JwtRegisteredClaimNames.Jti
            && !claim.Type.Equals("locale", StringComparison.OrdinalIgnoreCase)).ToList();
        var identity = TokenBindings.Read(claims);
        if (identity is not { Actor: null, Home: null, Session: null } ||
            identity.Subject != subject || identity.Tenant != request.TargetTenantId)
        {
            throw new UnauthorizedException();
        }

        return claims;
    }

    private static string? TargetName(List<Claim> claims) =>
        claims.Find(claim => claim.Type == ClaimTypes.Name && !string.IsNullOrWhiteSpace(claim.Value))?.Value
        ?? claims.Find(claim => claim.Type == JwtRegisteredClaimNames.Name)?.Value;

    private async Task AuditAsync(CreateGrantInput grant, CancellationToken ct)
    {
        try
        {
            await securityAudit.ImpersonationStartedAsync(
                grant.ActorUserId, grant.ActorTenantId, grant.ImpersonatedUserId, grant.ImpersonatedTenantId,
                grant.ClientId ?? "unknown", grant.IpAddress ?? "unknown", grant.UserAgent ?? "unknown",
                grant.Reason, ct).ConfigureAwait(false);
        }
        catch
        {
            // A failed audit must never release a credential. The database
            // already accepted this JTI, so bound the cleanup independently
            // of a request that may itself have been canceled.
            await CloseUnauditedGrantAsync(grant.Jti).ConfigureAwait(false);
            throw;
        }
    }

    private async Task CloseUnauditedGrantAsync(string jti)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            var closed = await grantService.MarkEndedByJtiAsync(jti, deadline.Token).ConfigureAwait(false);
            if (closed is { EndedAtUtc: not null } or { RevokedAtUtc: not null })
            {
                return;
            }
        }
        catch (Exception)
        {
            // Preserve the original audit failure and never log exception data.
        }

        CleanupFailed(logger, null);
    }
}
