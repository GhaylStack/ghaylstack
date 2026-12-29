using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace GhaylStack.Modules.Identity.Services;

public sealed class TokenService(
    IOptions<JwtOptions> options,
    ILogger<TokenService> logger,
    IdentityMetrics metrics,
    TimeProvider timeProvider) : ITokenService
{
    private static readonly Action<ILogger, Exception?> LogIssued =
        LoggerMessage.Define(LogLevel.Debug, new EventId(1, "AccessIssued"), "Issued an access token.");

    private readonly JwtOptions _settings = options?.Value ?? throw new ArgumentNullException(nameof(options));

    public Task<TokenResponse> IssueAsync(
        string subject,
        IEnumerable<Claim> claims,
        string? tenant = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var accessExpiry = now.AddMinutes(_settings.AccessTokenMinutes);
        var refreshExpiry = now.AddDays(_settings.RefreshTokenDays);
        string access = Sign(subject, claims, accessExpiry);
        string refresh = BoundSession.RefreshPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        return Task.FromResult(new TokenResponse(access, refresh, refreshExpiry, accessExpiry));
    }

    public Task<(string AccessToken, DateTime ExpiresAtUtc)> IssueAccessOnlyAsync(
        string subject,
        IEnumerable<Claim> claims,
        TimeSpan? lifetime = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var duration = lifetime ?? TimeSpan.FromMinutes(_settings.AccessTokenMinutes);
        var expires = timeProvider.GetUtcNow().UtcDateTime.Add(duration);
        return Task.FromResult((Sign(subject, claims, expires), expires));
    }

    private string Sign(string subject, IEnumerable<Claim> claims, DateTime expires)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(claims);

        // Use the projected claim types verbatim. Only the verified caller supplies
        // the subject and tenant claims, including during impersonation.
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_settings.SigningKey));
        var jwt = new JwtSecurityToken(
            issuer: _settings.Issuer,
            audience: _settings.Audience,
            claims: claims,
            expires: expires,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

        string token = new JwtSecurityTokenHandler().WriteToken(jwt);
        metrics.TokenGenerated(subject);
        LogIssued(logger, null);
        return token;
    }
}
