using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Tokens.RefreshToken;
using GhaylStack.Modules.Identity.Localization;
using GhaylStack.Modules.Identity.Services;
using Mediator;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace GhaylStack.Modules.Identity.Features.v1.Tokens.RefreshToken;

public sealed class RefreshTokenCommandHandler(
    IIdentityService identityService,
    ITokenService tokenService,
    ISecurityAudit securityAudit,
    IRequestContext requestContext,
    ISessionService sessionService,
    ILogger<RefreshTokenCommandHandler> logger)
    : ICommandHandler<RefreshTokenCommand, RefreshTokenCommandResponse>
{
    private static readonly Action<ILogger, Exception?> UnreadableHint = LoggerMessage.Define(
        LogLevel.Debug, new EventId(0, nameof(UnreadableHint)), "Ignored unreadable optional access token.");

    public async ValueTask<RefreshTokenCommandResponse> Handle(
        RefreshTokenCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var client = requestContext.ClientId;
        var verified = await identityService.ValidateRefreshTokenAsync(
            request.RefreshToken, cancellationToken).ConfigureAwait(false);
        if (verified is not { } principal || string.IsNullOrWhiteSpace(request.RefreshToken)
            || string.IsNullOrWhiteSpace(principal.Item1) || principal.Item2 is null)
        {
            throw await DeniedAsync("unknown", "InvalidRefreshToken").ConfigureAwait(false);
        }

        var (subject, verifiedClaims) = principal;
        var claims = verifiedClaims.ToArray();
        if (claims.Any(c => (c.Type is ClaimTypes.NameIdentifier or JwtRegisteredClaimNames.Sub)
            && !string.Equals(c.Value, subject, StringComparison.Ordinal)))
        {
            throw await DeniedAsync("unknown", "InvalidRefreshToken").ConfigureAwait(false);
        }

        var fingerprint = BoundSession.Fingerprint(request.RefreshToken);
        var (valid, tracked) = await sessionService.ResolveRotationAsync(
            subject, fingerprint, cancellationToken).ConfigureAwait(false);

        // Only the session authority can approve migration of an older, untracked credential.
        if (!valid || tracked == Guid.Empty
            || (tracked is null && request.RefreshToken.StartsWith(BoundSession.RefreshPrefix, StringComparison.Ordinal)))
        {
            throw await DeniedAsync(subject, "SessionRevoked").ConfigureAwait(false);
        }

        if (HasMismatchedSubject(request.Token, subject))
        {
            throw await DeniedAsync(subject, "RefreshTokenSubjectMismatch")
                .ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var id = tracked ?? Guid.NewGuid();
        var replacement = await tokenService.IssueAsync(
            subject, BoundSession.Bind(claims, id), tenant: null, ct: cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        // RotateAsync owns the single-use check and the durable swap. Never return a candidate on failure.
        var ip = string.IsNullOrWhiteSpace(requestContext.IpAddress) ? "unknown" : requestContext.IpAddress;
        var agent = string.IsNullOrWhiteSpace(requestContext.UserAgent) ? "unknown" : requestContext.UserAgent;
        await sessionService.RotateAsync(
            subject, request.RefreshToken, replacement, id, !tracked.HasValue, ip, agent, cancellationToken)
            .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        await securityAudit.TokenRevokedAsync(subject, client, "RefreshTokenRotated", cancellationToken)
            .ConfigureAwait(false);
        var name = claims.FirstOrDefault(c => c.Type == ClaimTypes.Name)?.Value ?? string.Empty;
        await securityAudit.TokenIssuedAsync(
            subject, name, client, BoundSession.Fingerprint(replacement.AccessToken),
            replacement.AccessTokenExpiresAt, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return new RefreshTokenCommandResponse(
            replacement.AccessToken, replacement.RefreshToken, replacement.RefreshTokenExpiresAt);

        async ValueTask<CustomException> DeniedAsync(string owner, string reason)
        {
            await securityAudit.TokenRevokedAsync(owner, client, reason, cancellationToken).ConfigureAwait(false);
            return reason switch
            {
                "SessionRevoked" => new UnauthorizedException("Session has been revoked.")
                    .Localized<IdentityResources>("Identity.SessionRevoked"),
                "RefreshTokenSubjectMismatch" => new UnauthorizedException("Access token subject mismatch.")
                    .Localized<IdentityResources>("Identity.AccessTokenSubjectMismatch"),
                _ => new UnauthorizedException("Invalid refresh token.")
                    .Localized<IdentityResources>("Identity.InvalidRefreshToken")
            };
        }
    }

    private bool HasMismatchedSubject(string? token, string subject)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        // Untrusted hints may veto a rotation. They never supply claims or credentials.
        try
        {
            var reader = new JwtSecurityTokenHandler();
            if (reader.CanReadToken(token))
            {
                return reader.ReadJwtToken(token).Claims.Any(c =>
                    (c.Type is JwtRegisteredClaimNames.Sub or ClaimTypes.NameIdentifier)
                    && !string.Equals(c.Value, subject, StringComparison.Ordinal));
            }
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or SecurityTokenException or JsonException)
        {
            // Decoder exceptions may contain token data and must never be logged.
        }

        UnreadableHint(logger, null);
        return false;
    }
}
