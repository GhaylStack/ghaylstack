using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Events;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Tokens.TokenGeneration;
using GhaylStack.Modules.Identity.Localization;
using GhaylStack.Modules.Identity.Services;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Tokens.TokenGeneration;

public sealed class GenerateTokenCommandHandler(
    IIdentityService identityService,
    ITokenService tokenService,
    ISecurityAudit securityAudit,
    IRequestContext requestContext,
    IOutboxStore outboxStore,
    IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
    ISessionService sessionService) : ICommandHandler<GenerateTokenCommand, TokenResponse>
{
    public async ValueTask<TokenResponse> Handle(GenerateTokenCommand request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = multiTenantContextAccessor.MultiTenantContext?.TenantInfo;
        var client = requestContext.ClientId;
        var ip = string.IsNullOrWhiteSpace(requestContext.IpAddress) ? "unknown" : requestContext.IpAddress;
        var agent = string.IsNullOrWhiteSpace(requestContext.UserAgent) ? "unknown" : requestContext.UserAgent;

        var validated = tenant is { IsActive: true } && !string.IsNullOrWhiteSpace(tenant.Id)
            ? await identityService.ValidateCredentialsAsync(
                request.Email, request.Password, request.TwoFactorCode, cancellationToken).ConfigureAwait(false)
            : null;

        if (tenant is null || validated is not { } principal
            || string.IsNullOrWhiteSpace(principal.Item1) || principal.Item2 is null)
        {
            throw await DeniedAsync().ConfigureAwait(false);
        }

        var (subject, verifiedClaims) = principal;
        var claims = verifiedClaims.ToArray();
        if (claims.Any(c => ((c.Type is ClaimTypes.NameIdentifier or "sub") && c.Value != subject)
            || (c.Type == ClaimConstants.Tenant && c.Value != tenant.Id)))
        {
            throw await DeniedAsync().ConfigureAwait(false);
        }

        var name = claims.FirstOrDefault(c => c.Type == ClaimTypes.Name)?.Value ?? string.Empty;
        await securityAudit.LoginSucceededAsync(subject, name, client, ip, agent, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var response = await BoundSession.IssueAsync(
            identityService, tokenService, sessionService, subject, claims, tenant.Id, ip, agent, cancellationToken)
            .ConfigureAwait(false);

        var fingerprint = BoundSession.Fingerprint(response.AccessToken);
        await securityAudit.TokenIssuedAsync(
            subject, name, client, fingerprint, response.AccessTokenExpiresAt, cancellationToken).ConfigureAwait(false);
        var generated = new TokenGeneratedIntegrationEvent(
            Id: Guid.NewGuid(),
            OccurredOnUtc: DateTime.UtcNow,
            TenantId: tenant.Id,
            CorrelationId: Guid.NewGuid().ToString("D"),
            Source: "Identity",
            UserId: subject,
            Email: request.Email,
            ClientId: client,
            IpAddress: ip,
            UserAgent: agent,
            TokenFingerprint: fingerprint,
            AccessTokenExpiresAtUtc: response.AccessTokenExpiresAt);
        await outboxStore.AddAsync(generated, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return response;

        async ValueTask<LocalizedUnauthorizedAccessException> DeniedAsync()
        {
            await securityAudit.LoginFailedAsync(
                request.Email, client, "InvalidCredentials", ip, cancellationToken).ConfigureAwait(false);
            return new LocalizedUnauthorizedAccessException("Identity.InvalidCredentials")
            {
                MessageKey = "Identity.InvalidCredentials",
                ResourceSource = typeof(IdentityResources)
            };
        }
    }
}
