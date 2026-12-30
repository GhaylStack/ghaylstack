using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Modules.Identity.Contracts.v1.Users.SetProfileImage;
using GhaylStack.Modules.Identity.Features.v1.Users;
using GhaylStack.Modules.Identity.Features.v1.Users.SetProfileImage;
using Identity.Tests.Support;
using Shouldly;
using Xunit;

namespace Identity.Tests.Validators;

public sealed class ProfileImageValidatorTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("https://cdn.example.com/me.png", true)]
    [InlineData("/public/tenants/root/user/2026/11/abc/me.png", true)]
    [InlineData("../../web.config", false)]
    [InlineData("..\\..\\appsettings.json", false)]
    [InlineData("C:\\inetpub\\wwwroot\\web.config", false)]
    [InlineData("\\\\attacker\\share\\x.png", false)]
    [InlineData("file:///C:/Windows/win.ini", false)]
    [InlineData("javascript:alert(1)", false)]
    public void SetProfileImage_Should_AcceptOnlyHttpUrlsAndSafeServerPaths(string? imageUrl, bool expectedValid)
    {
        var validator = new SetProfileImageCommandValidator(SharedResourcesLocalizerFactory.Create());
        var change = new SetProfileImageCommand(imageUrl);

        validator.Validate(change).IsValid.ShouldBe(expectedValid);
    }

    [Fact]
    public void UserImage_Should_Reject_BytesThatAreNotThePromisedImage()
    {
        var validator = new UserImageValidator(SharedResourcesLocalizerFactory.Create());
        var markup = Avatar("<html><script>alert(1)</script></html>"u8);
        validator.Validate(markup).IsValid.ShouldBeFalse();

        var withPngHeader = Avatar([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01]);
        validator.Validate(withPngHeader).IsValid.ShouldBeTrue();

        static FileUploadRequest Avatar(ReadOnlySpan<byte> bytes) => new()
        {
            FileName = "avatar.png",
            ContentType = "image/png",
            Data = [.. bytes]
        };
    }
}
