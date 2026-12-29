using System.Collections.Immutable;
using System.Security.Claims;
using System.Text.Json;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Identity.Claims;
using GhaylStack.Modules.Identity.Caching;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Services;
using Xunit;

namespace Identity.Tests.Services;

public sealed class IdentityProjectionBoundaryTests
{
    [Fact]
    public void AnAnonymousIdentityCannotElevateAFallbackActor()
    {
        var current = new CurrentUserService();
        var fallback = Guid.NewGuid();
        current.SetCurrentUserId(null!);
        current.SetCurrentUserId(string.Empty);
        current.SetCurrentUserId(Guid.Empty.ToString());
        current.SetCurrentUserId(fallback.ToString());
        var identity = new ClaimsIdentity([
            new Claim(ClaimTypes.Name, "guest"),
            new Claim(ClaimTypes.Role, "operator"),
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim("tenant", "unverified")
        ]);

        current.SetCurrentUser(new ClaimsPrincipal(identity));

        Assert.Equal(fallback, current.GetUserId());
        Assert.Equal("guest", current.Name);
        Assert.False(current.IsAuthenticated());
        Assert.False(current.IsInRole("operator"));
        Assert.Equal(string.Empty, current.GetTenant());
        Assert.Equal(string.Empty, current.GetUserEmail());
        Assert.Equal(identity.Claims, current.GetUserClaims());
        Assert.Throws<CustomException>(() => current.SetCurrentUserId(Guid.NewGuid().ToString()));
        Assert.Throws<CustomException>(() => current.SetCurrentUser(new ClaimsPrincipal()));
    }

    [Fact]
    public void AuthenticatedIdentityDoesNotInheritMissingClaimsFromTheFallback()
    {
        var current = new CurrentUserService();
        var identity = new ClaimsIdentity([new Claim("grant", "reader")], "local", "display", "grant");
        current.SetCurrentUser(new ClaimsPrincipal(identity));
        current.SetCurrentUserId(Guid.NewGuid().ToString());

        Assert.True(current.IsAuthenticated());
        Assert.Equal(Guid.Empty, current.GetUserId());
        Assert.Null(current.GetUserEmail());
        Assert.Null(current.GetTenant());
        Assert.True(current.IsInRole("reader"));
        Assert.False(current.IsInRole("Reader"));
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, "malformed"));
        Assert.Throws<FormatException>(() => current.GetUserId());
    }

    [Fact]
    public void ClaimReaderUsesFirstValueAndRequiresAbsoluteImageAndUnixTime()
    {
        var identity = new ClaimsIdentity([
            new Claim("tenant", "first"), new Claim("tenant", "second"),
            new Claim("image_url", "relative/asset")
        ]);
        var principal = new ClaimsPrincipal(identity);

        Assert.Equal("first", principal.GetTenant());
        Assert.Null(principal.GetImageUrl());
        Assert.Throws<InvalidOperationException>(() => principal.GetExpiration());
        identity.AddClaim(new Claim("exp", "0"));
        Assert.Equal(DateTimeOffset.UnixEpoch, principal.GetExpiration());
    }

    [Fact]
    public void LocaleAndJwtNameHaveIndependentFallbackRules()
    {
        var user = new GhaylUser { Email = "projection@example.invalid", Locale = "  " };
        var acquired = IdentityService.CreateBasicClaims(user, "acme");
        Assert.Equal(string.Empty, Assert.Single(acquired, claim => claim.Type == "fullName").Value);
        Assert.Equal(user.Email, Assert.Single(acquired, claim => claim.Type == "name").Value);
        Assert.DoesNotContain(acquired, claim => claim.Type == "locale");

        user.Locale = "ar";
        user.FirstName = "نُور";
        var refreshed = IdentityService.CreateBasicClaims(user, "acme");
        var projection = new ClaimsPrincipal(new ClaimsIdentity(refreshed));
        Assert.Equal(user.FirstName, projection.GetFullName());
        Assert.Equal(user.Id, projection.GetUserId());
        Assert.Equal("ar", projection.FindFirst("locale")?.Value);
        Assert.NotEqual(Assert.Single(acquired, claim => claim.Type == "jti").Value, projection.FindFirst("jti")?.Value);
    }

    [Fact]
    public void DeserializedPermissionSetRetainsOrdinalMembership()
    {
        var grants = new PermissionSet(ImmutableArray.Create("view", "edit"));
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(grants);
        var result = JsonSerializer.Deserialize<PermissionSet>(payload);

        Assert.NotNull(result);
        Assert.True(result.Contains("view"));
        Assert.False(result.Contains("View"));
        Assert.False(PermissionSet.Empty.Contains("view"));
    }
}
