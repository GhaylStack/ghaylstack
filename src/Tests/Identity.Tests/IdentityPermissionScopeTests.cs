using System.Security.Claims;
using GhaylStack.Framework.Caching;
using GhaylStack.Modules.Identity.Services;
using Xunit;

namespace Identity.Tests.Services;

public sealed class IdentityPermissionScopeTests
{
    [Theory]
    [InlineData("subject", "home", "data", "home")]
    [InlineData("Subject", "home", "data", "data")]
    [InlineData("other", "home", "data", "data")]
    [InlineData("subject", null, "data", null)]
    [InlineData("subject", "home", null, null)]
    [InlineData("subject", "home", " ", null)]
    public void OnlyAnExactAuthenticatedSubjectCanSelectItsHome(
        string requested,
        string? home,
        string? active,
        string? expected)
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "subject")], "local");
        if (home is not null)
        {
            identity.AddClaim(new Claim("tenant", home));
        }

        var extra = new ClaimsIdentity([new Claim("tenant", "unverified")]);
        var principal = new ClaimsPrincipal([identity, extra]);

        Assert.Equal(expected, UserPermissionService.ResolveHomeId(principal, requested, active));
    }

    [Fact]
    public void AnonymousClaimsCannotSelectADifferentStore()
    {
        var guest = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, "subject"),
            new Claim("tenant", "other")
        ]));

        Assert.Equal("active", UserPermissionService.ResolveHomeId(guest, "subject", "active"));
        Assert.Null(UserPermissionService.ResolveHomeId(guest, "subject", null));
    }

    [Fact]
    public void CachePartitionsPreserveDelimitersAndOrdinalText()
    {
        const string tenant = "ع:ب";
        const string subject = "س";
        string scoped = CacheKeys.UserPermissions(tenant, subject);
        Assert.Equal("perm:v2:3:ع:ب:1:س", scoped);
        Assert.NotEqual(scoped, CacheKeys.UserPermissions("ع", "ب:س"));
        Assert.NotEqual(scoped, CacheKeys.UserPermissions("other", subject));
        Assert.NotEqual(scoped, CacheKeys.UserPermissions(subject));
    }
}
