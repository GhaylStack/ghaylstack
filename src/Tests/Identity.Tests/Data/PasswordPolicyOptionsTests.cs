using GhaylStack.Modules.Identity.Data;
using Shouldly;
using Xunit;

namespace Identity.Tests.Data;

public sealed class PasswordPolicyOptionsTests
{
    [Fact]
    public void DefaultValues_Should_BeSecure()
    {
        var defaults = new PasswordPolicyOptions();

        defaults.PasswordHistoryCount.ShouldBe(5);
        defaults.PasswordExpiryDays.ShouldBe(90);
        defaults.PasswordExpiryWarningDays.ShouldBe(14);
        defaults.EnforcePasswordExpiry.ShouldBeTrue();
    }

    [Fact]
    public void PasswordHistoryCount_Should_BeSettable()
    {
        var policy = new PasswordPolicyOptions { PasswordHistoryCount = 10 };
        policy.PasswordHistoryCount.ShouldBe(10);
    }

    [Fact]
    public void PasswordExpiryDays_Should_BeSettable()
    {
        var policy = new PasswordPolicyOptions { PasswordExpiryDays = 30 };
        policy.PasswordExpiryDays.ShouldBe(30);
    }

    [Fact]
    public void PasswordExpiryWarningDays_Should_BeSettable()
    {
        var policy = new PasswordPolicyOptions { PasswordExpiryWarningDays = 7 };
        policy.PasswordExpiryWarningDays.ShouldBe(7);
    }

    [Fact]
    public void EnforcePasswordExpiry_Should_BeSettable()
    {
        var policy = new PasswordPolicyOptions { EnforcePasswordExpiry = false };
        policy.EnforcePasswordExpiry.ShouldBeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(100)]
    public void PasswordHistoryCount_Should_AcceptAnyInteger(int value)
    {
        var policy = new PasswordPolicyOptions { PasswordHistoryCount = value };
        policy.PasswordHistoryCount.ShouldBe(value);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(365)]
    [InlineData(730)]
    public void PasswordExpiryDays_Should_AcceptAnyInteger(int value)
    {
        var policy = new PasswordPolicyOptions { PasswordExpiryDays = value };
        policy.PasswordExpiryDays.ShouldBe(value);
    }
}
