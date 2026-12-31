using System.Net;
using System.Text;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Files.Services.Uploads;

namespace Files.Tests.Acceptance;

public sealed class PendingUploadNameTests
{
    private static readonly Guid Asset = Guid.Parse("be798429-8af2-41ec-9d35-c5b9b5c1101c");

    [Theory]
    [InlineData(256)]
    [InlineData(260)]
    public void OverflowRequiresAnAssetIdentity(int length)
    {
        var submitted = new string('k', length - 4) + ".png";
        Denied(submitted, Guid.Empty);
    }

    [Theory]
    [InlineData(261)]
    [InlineData(512)]
    public void TheAdapterCannotExtendTheSubmissionBudget(int length)
    {
        Denied(new string('v', length - 4) + ".pdf", Asset);
    }

    [Fact]
    public void TheLastSeparatorMustLeaveRoomForAStemAndAnExtension()
    {
        Denied(new string('z', 256), Asset);
        Denied("." + new string('x', 255), Asset);
        Denied(new string('a', 255) + ".", Asset);
        Denied("x." + new string('h', 254), Asset);
    }

    [Theory]
    [InlineData(".j g")]
    [InlineData(".ما")]
    [InlineData(".txt:")]
    [InlineData(".t%2f")]
    [InlineData(".x\\y")]
    [InlineData(".x/y")]
    [InlineData(".png\u007f")]
    public void SanitizationCannotRepairAnUnsafeOverflowSuffix(string suffix)
    {
        ArgumentNullException.ThrowIfNull(suffix);
        Denied(new string('ر', 260 - suffix.Length) + suffix, Asset);
    }

    [Theory]
    [InlineData(256, ".a7-_AZ")]
    [InlineData(260, ".pDf")]
    public void AGrantRetainsTheFinalSuffixAndItsExactCase(int length, string suffix)
    {
        ArgumentNullException.ThrowIfNull(suffix);
        var submitted = "a.b." + new string('غ', length - 4 - suffix.Length) + suffix;
        var leaf = PendingUploadName.ForStorage(submitted, Asset);
        Assert.EndsWith(suffix, leaf, StringComparison.Ordinal);
        Assert.InRange(Encoding.UTF8.GetByteCount(leaf), suffix.Length + 1, 255);
        Assert.Equal(leaf, PendingUploadName.ForStorage(submitted, Asset));
    }

    [Fact]
    public void ALongExtensionMayOccupyAllButOneUnit()
    {
        var suffix = "." + new string('Z', 253);
        var leaf = PendingUploadName.ForStorage("budget" + suffix, Asset);
        Assert.Equal(255, Encoding.UTF8.GetByteCount(leaf));
        Assert.EndsWith(suffix, leaf, StringComparison.Ordinal);
        Assert.True(char.IsAsciiLetterOrDigit(leaf[0]));
    }

    [Fact]
    public void AnExistingShortLeafDoesNotAcquireAReplacementStem()
    {
        var prefix = new string('a', 249);
        Assert.Equal(prefix + "__.PDF", PendingUploadName.ForStorage(prefix + "غ .PDF", Asset));
    }

    private static void Denied(string submitted, Guid assetId)
    {
        var error = Assert.Throws<ForbiddenException>(() => PendingUploadName.ForStorage(submitted, assetId));
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal("Error.ForbiddenAccess", error.MessageKey);
        Assert.DoesNotContain(submitted, error.Message, StringComparison.Ordinal);
    }
}
