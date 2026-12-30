using GhaylStack.Framework.Storage;
using Shouldly;
using Xunit;

namespace Framework.Tests.Storage;

public sealed class FileTypeMetadataTests
{
    [Fact]
    public void FileValidationRules_Should_DefaultToFiveMb_When_NotSet()
    {
        var defaults = new FileValidationRules();
        defaults.MaxSizeInMB.ShouldBe(5);
        defaults.AllowedExtensions.ShouldBeEmpty();
    }

    [Fact]
    public void GetRules_Should_ReturnImageRules_When_ImageRequested()
    {
        var image = FileTypeMetadata.GetRules(FileType.Image);
        image.MaxSizeInMB.ShouldBe(5);

        var extensions = image.AllowedExtensions;
        extensions.ShouldContain(".png");
        extensions.ShouldContain(".jpg");
        extensions.ShouldContain(".jpeg");
        extensions.ShouldContain(".ico");
    }

    [Fact]
    public void GetRules_Should_ReturnPdfRules_When_PdfRequested()
    {
        var pdf = FileTypeMetadata.GetRules(FileType.Pdf);
        pdf.MaxSizeInMB.ShouldBe(10);
        pdf.AllowedExtensions.ShouldHaveSingleItem();
        pdf.AllowedExtensions.ShouldContain(".pdf");
    }

    [Fact]
    public void GetRules_Should_Throw_When_TypeUnsupported()
    {
        Should.Throw<NotSupportedException>(() => FileTypeMetadata.GetRules(FileType.Document));
    }
}
