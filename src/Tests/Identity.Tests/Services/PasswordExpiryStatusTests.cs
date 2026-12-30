using GhaylStack.Modules.Identity.Contracts.DTOs;
using Shouldly;
using Xunit;

namespace Identity.Tests.Services;

public sealed class PasswordExpiryStatusTests
{
    [Fact]
    public void Status_Should_ReturnExpired_When_IsExpiredTrue()
    {
        var expiry = WithDeadline(-10, expired: true, warn: false);
        expiry.Status.ShouldBe("Expired");
    }

    [Fact]
    public void Status_Should_ReturnExpiringSoon_When_WithinWarningPeriod()
    {
        var expiry = WithDeadline(5, expired: false, warn: true);
        expiry.Status.ShouldBe("Expiring Soon");
    }

    [Fact]
    public void Status_Should_ReturnValid_When_NotExpiredAndNotExpiringSoon()
    {
        var expiry = WithDeadline(60, expired: false, warn: false);
        expiry.Status.ShouldBe("Valid");
    }

    [Fact]
    public void Status_Should_PrioritizeExpired_Over_ExpiringSoon()
    {
        var expiry = WithDeadline(-1, expired: true, warn: true);
        expiry.Status.ShouldBe("Expired");
    }

    [Fact]
    public void Properties_Should_BeSettableAndGettable()
    {
        var deadline = new DateTime(2024, 12, 31, 12, 0, 0, DateTimeKind.Utc);
        var expiry = new PasswordExpiryStatusDto
        {
            IsExpired = true,
            IsExpiringWithinWarningPeriod = false,
            DaysUntilExpiry = -5,
            ExpiryDate = deadline
        };

        expiry.IsExpired.ShouldBeTrue();
        expiry.IsExpiringWithinWarningPeriod.ShouldBeFalse();
        expiry.DaysUntilExpiry.ShouldBe(-5);
        expiry.ExpiryDate.ShouldBe(deadline);
    }

    [Fact]
    public void ExpiryDate_Should_AllowNull()
    {
        var expiry = new PasswordExpiryStatusDto
        {
            IsExpired = false,
            IsExpiringWithinWarningPeriod = false,
            DaysUntilExpiry = int.MaxValue,
            ExpiryDate = null
        };

        expiry.ExpiryDate.ShouldBeNull();
        expiry.Status.ShouldBe("Valid");
    }

    [Fact]
    public void DefaultValues_Should_BeDefaults()
    {
        var expiry = new PasswordExpiryStatusDto();

        expiry.IsExpired.ShouldBeFalse();
        expiry.IsExpiringWithinWarningPeriod.ShouldBeFalse();
        expiry.DaysUntilExpiry.ShouldBe(0);
        expiry.ExpiryDate.ShouldBeNull();
        expiry.Status.ShouldBe("Valid");
    }

    private static PasswordExpiryStatusDto WithDeadline(int days, bool expired, bool warn) =>
        new()
        {
            IsExpired = expired,
            IsExpiringWithinWarningPeriod = warn,
            DaysUntilExpiry = days,
            ExpiryDate = DateTime.UtcNow.AddDays(days)
        };
}
