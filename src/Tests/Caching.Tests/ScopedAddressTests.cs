using Xunit;

namespace GhaylStack.Framework.Caching.Tests.Independent;

public sealed class ScopedAddressTests
{
    [Fact]
    public void EstablishedAddressesPreserveCallerText()
    {
        Assert.Equal("perm:u:U:١", CacheKeys.UserPermissions("U:١"));
        Assert.Equal("theme:t:T:٣", CacheKeys.TenantTheme("T:٣"));
        Assert.Equal("theme:default", CacheKeys.DefaultTheme);
        Assert.Equal("idem:t:T:actor:operation:id", CacheKeys.IdempotencyEntry("T", "actor:operation:id"));
        Assert.Equal("impgrant:J:1", CacheKeys.ImpersonationGrantStatus("J:1"));
        Assert.Equal("permissions", CacheKeys.Tags.Permissions);
        Assert.Equal("themes", CacheKeys.Tags.Themes);
        Assert.Equal("idempotency", CacheKeys.Tags.Idempotency);
        Assert.Equal("tenant:T:١", CacheKeys.Tags.Tenant("T:١"));
        Assert.Equal("user:U:٢", CacheKeys.Tags.User("U:٢"));
    }

    [Fact]
    public void PermissionsUseOrdinalUtf16LengthsAndPreserveSeparators()
    {
        Assert.Equal("perm:v2:4:غ:🌙:3:U:1", CacheKeys.UserPermissions("غ:🌙", "U:1"));
        Assert.Equal("perm:v2:3: A :2: u", CacheKeys.UserPermissions(" A ", " u"));
        Assert.NotEqual(CacheKeys.UserPermissions("a:b", "c"), CacheKeys.UserPermissions("a", "b:c"));
        Assert.NotEqual(CacheKeys.UserPermissions("a", "u"), CacheKeys.UserPermissions("A", "u"));
        Assert.NotEqual(CacheKeys.UserPermissions("A", "é"), CacheKeys.UserPermissions("A", "e\u0301"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\t")]
    [InlineData("\u2003")]
    public void MissingTenantOrSubjectCannotFormAnAddress(string? invalid)
    {
        var tenant = Assert.ThrowsAny<ArgumentException>(() => CacheKeys.UserPermissions(invalid!, "subject"));
        var subject = Assert.ThrowsAny<ArgumentException>(() => CacheKeys.UserPermissions("tenant", invalid!));
        Assert.Equal("tenantId", tenant.ParamName);
        Assert.Equal("userId", subject.ParamName);
    }
}
