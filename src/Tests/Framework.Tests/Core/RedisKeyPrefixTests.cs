using GhaylStack.Framework.Core.Common;
using Shouldly;
using Xunit;

namespace Framework.Tests.Core;

public sealed class RedisKeyPrefixTests
{
    public static TheoryData<string?, string> ValidPrefixes => new()
    {
        { null, "" },
        { "", "" },
        { ":", "" },
        { "MyApp", "MyApp:" },
        { "MyApp:prod", "MyApp:prod:" },
        { "MyApp:prod:", "MyApp:prod:" },
        { "MyApp:prod::", "MyApp:prod:" },
        { "My.App-1_x:prod", "My.App-1_x:prod:" }
    };

    public static TheoryData<string> InvalidPrefixes => new()
    {
        "{MyApp}", "MyApp:{prod", "MyApp}",
        "   ", " MyApp", "MyApp ", "My App",
        "MyApp\t", "MyApp\n"
    };

    [Theory]
    [MemberData(nameof(ValidPrefixes))]
    public void Normalize_Should_YieldEmptyOrExactlyOneTrailingColon(string? configured, string expected)
    {
        var normalized = RedisKeyPrefix.Normalize(configured);

        normalized.ShouldBe(expected);
    }

    [Theory]
    [MemberData(nameof(InvalidPrefixes))]
    public void Normalize_Should_Reject_HashTagBracesAndWhitespace(string configured)
    {
        void NormalizeSetting() => RedisKeyPrefix.Normalize(configured);

        var rejection = Should.Throw<InvalidOperationException>(NormalizeSetting);
        rejection.Message.ShouldContain(RedisKeyPrefix.ConfigurationKey);
    }
}
