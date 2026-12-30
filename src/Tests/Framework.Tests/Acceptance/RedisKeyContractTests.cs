using System.Reflection;
using GhaylStack.Framework.Core.Common;

namespace GhaylStack.Framework.Tests.Acceptance;

public sealed class RedisKeyContractTests
{
    [Fact]
    public void ConsumersCanEmbedTheSettingAndCallThePublishedSignature()
    {
        const string embeddedKey = RedisKeyPrefix.ConfigurationKey;
        Assert.Equal("CachingOptions:KeyPrefix", embeddedKey);
        Assert.Equal("x:", RedisKeyPrefix.Normalize(configured: "x"));

        Type prefix = typeof(RedisKeyPrefix);
        Assert.True(prefix.IsPublic && prefix.IsAbstract && prefix.IsSealed);
        MethodInfo? operation = prefix.GetMethod(nameof(RedisKeyPrefix.Normalize), [typeof(string)]);
        Assert.NotNull(operation);
        Assert.True(operation.IsStatic);
        Assert.Equal(typeof(string), operation.ReturnType);
        ParameterInfo input = Assert.Single(operation.GetParameters());
        Assert.False(input.IsOptional);
        var annotations = new NullabilityInfoContext();
        Assert.Equal(NullabilityState.Nullable, annotations.Create(input).ReadState);
        Assert.Equal(NullabilityState.NotNull, annotations.Create(operation.ReturnParameter).ReadState);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData(":", "")]
    [InlineData("::::", "")]
    [InlineData("East.QA-2_4", "East.QA-2_4:")]
    [InlineData("East.QA-2_4:", "East.QA-2_4:")]
    [InlineData("East.QA-2_4:::", "East.QA-2_4:")]
    [InlineData(":A::Zone::", ":A::Zone:")]
    [InlineData(":::alpha:::Beta", ":::alpha:::Beta:")]
    [InlineData("بيئة:مسقط", "بيئة:مسقط:")]
    [InlineData("e\u0301:é:🚀::", "e\u0301:é:🚀:")]
    [InlineData("a\u200Bb\u200Dc", "a\u200Bb\u200Dc:")]
    [InlineData("｛name｝：", "｛name｝：:")]
    [InlineData("@/[%]*?!\\-.$|", "@/[%]*?!\\-.$|:")]
    public void OnlyTheTrailingAsciiDelimiterRunChanges(string? configured, string expected)
    {
        string normalized = RedisKeyPrefix.Normalize(configured);
        Assert.Equal(expected, normalized);
        Assert.Equal(expected, RedisKeyPrefix.Normalize(normalized));
    }

    [Fact]
    public void LongNamespacesRemainDistinctBeyondTheDedicatedChannelLimit()
    {
        string shared = new string('A', 128) + ":";
        Assert.Equal(shared + "N:", RedisKeyPrefix.Normalize(shared + "N::"));
        Assert.Equal(shared + "n:", RedisKeyPrefix.Normalize(shared + "n"));
    }

    [Theory]
    [InlineData("DataProtection-Keys")]
    [InlineData("quota:north:StorageBytes")]
    [InlineData("signalr:membership")]
    [InlineData("theme:t:north")]
    public void EquivalentReplicaPrefixesPreserveAddressesAcrossSuffixes(string suffix)
    {
        string address = RedisKeyPrefix.Normalize("lab:qa") + suffix;
        Assert.Equal("lab:qa:" + suffix, address);
        Assert.Equal(address, RedisKeyPrefix.Normalize("lab:qa::") + suffix);
        Assert.NotEqual(address, RedisKeyPrefix.Normalize("lab:stage") + suffix);
        Assert.Equal(suffix, RedisKeyPrefix.Normalize(null) + suffix);
    }

    [Fact]
    public void EveryWhitespaceControlAndAsciiBraceIsRejectedEvenAtTheEdges()
    {
        for (int code = char.MinValue; code <= char.MaxValue; code++)
        {
            char symbol = (char)code;
            if (char.IsWhiteSpace(symbol) || char.IsControl(symbol) || symbol is '{' or '}')
            {
                Reject(symbol.ToString());
                Reject($"{symbol}north");
                Reject($"north{symbol}");
                Reject($"::{symbol}::");
                Reject($"north:{symbol}south::");
            }
        }
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("\u00A0")]
    [InlineData("\u2028")]
    [InlineData("\u007F")]
    [InlineData("\u0080")]
    [InlineData("{")]
    [InlineData("}")]
    public void DiagnosticsExplainAllRestrictionsWithoutEchoingEitherPartOfTheValue(string invalid)
    {
        const string left = "ExampleLeft315";
        const string right = "ExampleRight724";
        string message = Reject(left + invalid + right).Message;
        Assert.Contains("CachingOptions:KeyPrefix", message, StringComparison.Ordinal);
        Assert.Matches(@"(?i)white[\s-]*space", message);
        Assert.Contains("control", message, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(@"(?i)(brace|curly\s+bracket|\{.*\})", message);
        Assert.DoesNotContain(left, message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(right, message, StringComparison.OrdinalIgnoreCase);
    }

    private static InvalidOperationException Reject(string configured) =>
        Assert.Throws<InvalidOperationException>(() => RedisKeyPrefix.Normalize(configured));
}
