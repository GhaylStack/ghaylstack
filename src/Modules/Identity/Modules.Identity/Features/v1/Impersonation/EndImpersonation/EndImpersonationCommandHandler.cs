using System.Net;
using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.EndImpersonation;
using GhaylStack.Modules.Identity.Localization;
using GhaylStack.Modules.Identity.Services;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Features.v1.Impersonation.EndImpersonation;

public sealed class EndImpersonationCommandHandler(
    IIdentityService identityService,
    IServiceProvider services,
    ISecurityAudit securityAudit,
    ICurrentUser currentUser,
    IRequestContext requestContext,
    IImpersonationGrantService grantService,
    ILogger<EndImpersonationCommandHandler> logger)
    : ICommandHandler<EndImpersonationCommand, TokenResponse>
{
    private static readonly Action<ILogger, Exception?> Ended =
        LoggerMessage.Define(LogLevel.Warning, new EventId(1, "ImpersonationEnded"),
            "An impersonation session ended. Details were recorded in the security audit.");

    public async ValueTask<TokenResponse> Handle(EndImpersonationCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var (jti, binding) = RequireBinding();
        if (grantService is not IImpersonationGrantAuthority authority
            || await authority.IsUnavailableAsync(jti, binding, cancellationToken).ConfigureAwait(false))
        {
            throw new UnauthorizedException();
        }

        // Ending a verified grant is final even when the actor is gone.
        // Only the caller that committed the close may attempt restoration.
        if (!await authority.TryEndActiveAsync(jti, binding, cancellationToken).ConfigureAwait(false))
        {
            throw new UnauthorizedException();
        }

        cancellationToken.ThrowIfCancellationRequested();
        var actor = await identityService.BuildClaimsForUserAsync(
            binding.ActorUserId, binding.ActorTenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException("Identity.OriginalActorNotFound")
                .Localized<IdentityResources>("Identity.OriginalActorNotFound");
        var claims = ActorClaims(binding, actor.Subject, actor.Claims);

        var replacement = await BoundSession.InTenantAsync(
            services, binding.ActorTenantId, RestoreAsync, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        await securityAudit.ImpersonationEndedAsync(
            binding.ActorUserId, binding.ActorTenantId, binding.TargetUserId, binding.TargetTenantId,
            requestContext.ClientId ?? "unknown", cancellationToken).ConfigureAwait(false);
        Ended(logger, null);
        return replacement;

        async Task<TokenResponse> RestoreAsync(IServiceProvider home)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tenant = home.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>()
                .MultiTenantContext.TenantInfo;
            if (tenant is not { IsActive: true } || tenant.Id != binding.ActorTenantId)
            {
                throw new UnauthorizedException();
            }

            var identity = home.GetRequiredService<IIdentityService>();
            var tokens = home.GetRequiredService<ITokenService>();
            var sessions = home.GetRequiredService<ISessionService>();
            cancellationToken.ThrowIfCancellationRequested();
            return await BoundSession.IssueAsync(
                identity, tokens, sessions, binding.ActorUserId, claims, binding.ActorTenantId,
                requestContext.IpAddress ?? "unknown", requestContext.UserAgent ?? "unknown",
                cancellationToken).ConfigureAwait(false);
        }
    }

    private (string Jti, ImpersonationBinding Binding) RequireBinding()
    {
        if (!currentUser.IsAuthenticated())
        {
            throw new UnauthorizedException();
        }

        var signed = TokenBindings.Read(currentUser.GetUserClaims() ?? []);
        if (signed is { Actor: null, Home: null })
        {
            throw new CustomException("Identity.NotAnImpersonationSession", errors: null,
                statusCode: HttpStatusCode.BadRequest)
                .Localized<IdentityResources>("Identity.NotAnImpersonationSession");
        }

        if (signed is not { Actor: not null, Home: not null, Subject: not null, Tenant: not null, Jti: not null, Session: null }
            || signed.Tenant != currentUser.GetTenant()
            || !Guid.TryParseExact(signed.Actor, "D", out var actor) || actor == Guid.Empty
            || signed.Actor != actor.ToString("D")
            || (signed.Home != signed.Tenant && signed.Home != MultitenancyConstants.Root.Id)
            || (Guid.TryParse(signed.Subject, out var target)
                && (target == Guid.Empty || (signed.Home == signed.Tenant && target == actor) || !IsCurrentTarget(target))))
        {
            throw new UnauthorizedException();
        }

        return (signed.Jti, new ImpersonationBinding(signed.Actor, signed.Home, signed.Subject, signed.Tenant));
    }

    private bool IsCurrentTarget(Guid target)
    {
        try
        {
            return currentUser.GetUserId() == target;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static Claim[] ActorClaims(
        ImpersonationBinding binding, string subject, IEnumerable<Claim> claims)
    {
        if (subject != binding.ActorUserId || claims is null)
        {
            throw new UnauthorizedException();
        }

        var projected = claims.ToArray();
        var actor = TokenBindings.Read(projected);
        if (actor is not { Actor: null, Home: null, Session: null }
            || actor.Subject != binding.ActorUserId || actor.Tenant != binding.ActorTenantId)
        {
            throw new UnauthorizedException();
        }

        return projected;
    }
}
