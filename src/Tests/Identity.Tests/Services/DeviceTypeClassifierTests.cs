using GhaylStack.Modules.Identity.Services;
using Shouldly;
using Xunit;

namespace Identity.Tests.Services;

public sealed class DeviceTypeClassifierTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Other")]
    public void Classify_Should_ReturnDesktop_When_DeviceFamilyIsNullEmptyOrOther(string? deviceFamily)
    {
        DeviceTypeClassifier.Classify(deviceFamily).ShouldBe("Desktop");
    }

    [Theory]
    [InlineData("Mac")]
    [InlineData("Windows")]
    [InlineData("Linux")]
    [InlineData("Chromebook")]
    public void Classify_Should_ReturnDesktop_When_DeviceFamilyIsUnrecognized(string deviceFamily)
    {
        DeviceTypeClassifier.Classify(deviceFamily).ShouldBe("Desktop");
    }

    [Theory]
    [InlineData("Mobile")]
    [InlineData("iPhone")]
    [InlineData("Android Phone")]
    [InlineData("Generic Smartphone")]
    public void Classify_Should_ReturnMobile_When_DeviceFamilyContainsMobileKeyword(string deviceFamily)
    {
        DeviceTypeClassifier.Classify(deviceFamily).ShouldBe("Mobile");
    }

    [Fact]
    public void Classify_Should_ReturnMobile_When_KeywordCasingDiffers()
    {
        DeviceTypeClassifier.Classify("IPHONE").ShouldBe("Mobile");
    }

    [Theory]
    [InlineData("Tablet")]
    [InlineData("iPad")]
    [InlineData("Samsung Tablet")]
    public void Classify_Should_ReturnTablet_When_DeviceFamilyContainsTabletKeyword(string deviceFamily)
    {
        DeviceTypeClassifier.Classify(deviceFamily).ShouldBe("Tablet");
    }

    [Fact]
    public void Classify_Should_PreferMobile_When_FamilyMatchesBothMobileAndTabletKeywords()
    {
        DeviceTypeClassifier.Classify("Android Tablet").ShouldBe("Mobile");
    }
}
