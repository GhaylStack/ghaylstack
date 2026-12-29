using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using GhaylStack.Modules.Identity;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using GhaylStack.Modules.Identity.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Identity.Tests.Services;

public sealed class IdentityTokenBoundaryTests
{
    [Fact]
    public async Task SignedClaimsKeepTheirTenantAndBothLifetimesUseOneInstant()
    {
        var ct = TestContext.Current.CancellationToken;
        using var services = new ServiceCollection().AddMetrics().AddSingleton<IdentityMetrics>().BuildServiceProvider();
        var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var settings = new JwtOptions
        {
            SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
            Issuer = "test-issuer",
            Audience = "test-audience",
            AccessTokenMinutes = 30,
            RefreshTokenDays = 2
        };
        var tokens = new TokenService(Options.Create(settings), NullLogger<TokenService>.Instance,
            services.GetRequiredService<IdentityMetrics>(), new FixedTime(now));
        Claim[] supplied = [new Claim("tenant", "home"), new Claim(ClaimTypes.Role, "auditor")];

        var first = await tokens.IssueAsync("actor", supplied, "selected", ct);
        var next = await tokens.IssueAsync("actor", supplied, "selected", ct);
        var limited = await tokens.IssueAccessOnlyAsync("actor", supplied, TimeSpan.FromMinutes(2), ct);

        Assert.Equal(now.AddMinutes(30).UtcDateTime, first.AccessTokenExpiresAt);
        Assert.Equal(now.AddDays(2).UtcDateTime, first.RefreshTokenExpiresAt);
        Assert.Equal(now.AddMinutes(2).UtcDateTime, limited.ExpiresAtUtc);
        Assert.StartsWith(BoundSession.RefreshPrefix, first.RefreshToken, StringComparison.Ordinal);
        Assert.Equal(32, Convert.FromBase64String(first.RefreshToken[BoundSession.RefreshPrefix.Length..]).Length);
        Assert.NotEqual(first.RefreshToken, next.RefreshToken);

        var validator = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var policy = new TokenValidationParameters
        {
            ValidIssuer = settings.Issuer,
            ValidAudience = settings.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(settings.SigningKey)),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateLifetime = true
        };
        var verified = await validator.ValidateTokenAsync(first.AccessToken, policy);
        Assert.True(verified.IsValid);
        var principal = new ClaimsPrincipal(verified.ClaimsIdentity);
        Assert.Equal(first.AccessTokenExpiresAt, verified.SecurityToken.ValidTo);
        Assert.True(principal.IsInRole("auditor"));
        Assert.Equal("home", Assert.Single(principal.Claims, claim => claim.Type == "tenant").Value);
        Assert.Null(principal.FindFirst("iat"));
        Assert.Null(principal.FindFirst("nbf"));
        Assert.Null(principal.FindFirst("sub"));
        var shortLived = await validator.ValidateTokenAsync(limited.AccessToken, policy);
        Assert.True(shortLived.IsValid);
        Assert.Equal(limited.ExpiresAtUtc, shortLived.SecurityToken.ValidTo);
    }

    [Fact]
    public void RefreshDigestIncludesTheSessionMarker()
    {
        string body = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string opaque = BoundSession.RefreshPrefix + body;
        string expected = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(opaque)));
        Assert.Equal(expected, IdentityService.HashToken(opaque));
        Assert.NotEqual(IdentityService.HashToken(body), IdentityService.HashToken(opaque));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
