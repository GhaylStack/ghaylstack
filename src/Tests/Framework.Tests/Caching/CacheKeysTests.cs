using GhaylStack.Framework.Caching;
using Shouldly;
using Xunit;
using Tags = GhaylStack.Framework.Caching.CacheKeys.Tags;

namespace Framework.Tests.Caching;

public sealed class CacheKeysTests
{
    private const string Tenant = "t-1";

    [Fact]
    public void DefaultTheme_Should_BeStableConstant()
    {
        var fallback = CacheKeys.DefaultTheme;
        fallback.ShouldBe("theme:default");
    }

    [Fact]
    public void TenantTheme_Should_ScopeByTenantId_When_Built()
    {
        var theme = CacheKeys.TenantTheme(Tenant);
        theme.ShouldBe("theme:t:t-1");
    }

    [Fact]
    public void IdempotencyEntry_Should_ScopeByTenantAndKey_When_Built()
    {
        var request = CacheKeys.IdempotencyEntry(Tenant, "abc");
        request.ShouldBe("idem:t:t-1:abc");
    }

    [Fact]
    public void UserPermissions_Should_ScopeByUserId_When_Built()
    {
        var permissions = CacheKeys.UserPermissions("u-123");
        permissions.ShouldBe("perm:u:u-123");
    }

    [Fact]
    public void ImpersonationGrantStatus_Should_IndexByJti_When_Built()
    {
        var grant = CacheKeys.ImpersonationGrantStatus("jti-9");
        grant.ShouldBe("impgrant:jti-9");
    }

    [Fact]
    public void Tags_Should_ExposeStableConstants()
    {
        Tags.Permissions.ShouldBe("permissions");
        Tags.Themes.ShouldBe("themes");
        Tags.Idempotency.ShouldBe("idempotency");
    }

    [Fact]
    public void Tags_Should_ScopeTenantAndUser_When_Built()
    {
        var tenantTag = Tags.Tenant(Tenant);
        var userTag = Tags.User("u-1");

        tenantTag.ShouldBe("tenant:t-1");
        userTag.ShouldBe("user:u-1");
    }
}
