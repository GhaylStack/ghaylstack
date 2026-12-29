using System.Collections.Frozen;
using System.Reflection;
using GhaylStack.Framework.Core;
using GhaylStack.Framework.Core.Common;
using GhaylStack.Framework.Core.Localization;
using Xunit;

namespace GhaylStack.Framework.Tests.Core.Compatibility;

public sealed class PersistentIdentifierContractTests
{
    [StoredName("File-v1")]
    private record RenamedUpload(int Version);

    private sealed record Preview() : RenamedUpload(2);

    [StoredName("File-v3")]
    private sealed record Revision() : RenamedUpload(3);

    [Fact]
    public void PersistentNamesSurviveClrRenamingAndOnlyApplyToTheDeclaringClass()
    {
        var usage = typeof(StoredNameAttribute).GetCustomAttribute<AttributeUsageAttribute>();
        Assert.NotNull(usage);
        Assert.False(usage.Inherited);
        Assert.False(usage.AllowMultiple);
        Assert.Equal(AttributeTargets.Class, usage.ValidOn);
        Assert.Equal("File-v1", StoredNameAttribute.For(type: typeof(RenamedUpload)));
        Assert.Equal(nameof(Preview), StoredNameAttribute.For(new Preview().GetType()));
        Assert.Equal("File-v3", StoredNameAttribute.For(new Revision().GetType()));
        Assert.Equal("Prefix.Original", new StoredNameAttribute(name: "Prefix.Original").Name);
        Assert.Throws<ArgumentNullException>("type", () => StoredNameAttribute.For(null!));
    }

    [Fact]
    public void ExternalKeySpellingsAreStable()
    {
        Assert.Equal("userId", QueryStringKeys.UserId);
        Assert.Equal("code", QueryStringKeys.Code);
        Assert.Equal("CachingOptions:KeyPrefix", RedisKeyPrefix.ConfigurationKey);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData(":", "")]
    [InlineData(":::::", "")]
    [InlineData("tenant", "tenant:")]
    [InlineData("UPPER:", "UPPER:")]
    [InlineData("mix:Case:::::", "mix:Case:")]
    [InlineData("a::b::c::", "a::b::c:")]
    [InlineData(":region:node", ":region:node:")]
    [InlineData("مخزن:عُمان", "مخزن:عُمان:")]
    public void NormalizationRetainsNamespacesAndIsIdempotent(string? configured, string expected)
    {
        var actual = RedisKeyPrefix.Normalize(configured: configured);
        Assert.Equal(expected, actual);
        Assert.Equal(actual, RedisKeyPrefix.Normalize(actual));
    }

    [Theory]
    [InlineData(" ")]
    [InlineData(" a")]
    [InlineData("a ")]
    [InlineData("a\tb")]
    [InlineData("a\rb")]
    [InlineData("a\nb")]
    [InlineData("a\0b")]
    [InlineData("a\u007fb")]
    [InlineData("a\u0080b")]
    [InlineData("a\u00a0b")]
    [InlineData("a\u2003b")]
    [InlineData("a\u2028b")]
    [InlineData("a\u202fb")]
    [InlineData("a\u3000b")]
    [InlineData("a{b")]
    [InlineData("a}b")]
    [InlineData("{a}:")]
    [InlineData("::\u2003::")]
    public void InvalidKeyNamespacesReportTheSettingWithoutReflectingTheInput(string invalid)
    {
        string configured = "synthetic:" + invalid;
        var error = Assert.Throws<InvalidOperationException>(() => RedisKeyPrefix.Normalize(configured));
        Assert.Contains(RedisKeyPrefix.ConfigurationKey, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(configured, error.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => RedisKeyPrefix.Normalize(invalid));
    }

    [Fact]
    public void PersistedCultureTagsHaveExactCaseAndNoAdditionalLocales()
    {
        FrozenSet<string> tags = SupportedCultures.Tags;
        Assert.Equal("en-US", SupportedCultures.Default);
        Assert.True(tags.SetEquals(["en-US", "ar-OM", "pt-BR"]));
        IReadOnlySet<string> accepted = tags;
        Assert.DoesNotContain("en-us", accepted);
        Assert.DoesNotContain("AR-OM", accepted);
        Assert.DoesNotContain("pt-br", accepted);
        Assert.DoesNotContain("en", accepted);
        Assert.DoesNotContain("ar", accepted);
    }
}
