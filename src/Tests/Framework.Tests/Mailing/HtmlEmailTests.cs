using GhaylStack.Framework.Mailing;
using Shouldly;
using Xunit;

namespace Framework.Tests.Mailing;

public sealed class HtmlEmailTests
{
    [Fact]
    public void Encode_Should_NeutraliseMarkup_When_ValueContainsTags()
    {
        var encoded = HtmlEmail.Encode("<script>alert(1)</script>");

        encoded.ShouldNotContain("<script>");
        encoded.ShouldBe("&lt;script&gt;alert(1)&lt;/script&gt;");
    }

    [Fact]
    public void Encode_Should_EncodeQuotes_When_ValueContainsThem()
    {
        var encoded = HtmlEmail.Encode("a \" and an ' quote");

        encoded.ShouldNotContain("\"");
        encoded.ShouldNotContain("'");
        encoded.ShouldBe("a &quot; and an &#39; quote");
    }

    [Fact]
    public void Encode_Should_TreatInputAsText_When_ItLooksLikeAnEntity()
    {
        HtmlEmail.Encode("Tom &amp; Jerry").ShouldBe("Tom &amp;amp; Jerry");
        HtmlEmail.Encode("Tom & Jerry").ShouldBe("Tom &amp; Jerry");
    }

    [Fact]
    public void Encode_Should_EntitiseLatin1ButNotHigherPlanes_When_ValueIsNonAscii()
    {
        HtmlEmail.Encode("Conceição").ShouldBe("Concei&#231;&#227;o");
        HtmlEmail.Encode("日本語").ShouldBe("日本語");
    }

    [Fact]
    public void Encode_Should_ReturnEmpty_When_ValueIsEmpty()
    {
        HtmlEmail.Encode(string.Empty).ShouldBeEmpty();
    }

    [Fact]
    public void Encode_Should_Throw_When_ValueIsNull()
    {
        Should.Throw<ArgumentNullException>(() => HtmlEmail.Encode(null!));
    }

    [Fact]
    public void Shell_Should_EmitCompleteDocument_When_Called()
    {
        var document = HtmlEmail.Shell("Heading", "<p>body</p>");

        document.ShouldStartWith("<!DOCTYPE html>");
        document.ShouldContain("<meta charset=\"utf-8\">");
        document.ShouldContain("<title>Heading</title>");
        document.ShouldContain("<p>body</p>");
    }

    [Fact]
    public void Shell_Should_EncodeHeading_When_HeadingContainsMarkup()
    {
        var document = HtmlEmail.Shell("<b>Hi</b>", "<p>body</p>");

        document.ShouldNotContain("<b>Hi</b>");
        document.ShouldContain("&lt;b&gt;Hi&lt;/b&gt;");
    }

    [Fact]
    public void Shell_Should_InsertInnerHtmlVerbatim_When_ItContainsMarkup()
    {
        const string markup = "<p><strong>bold</strong></p>";
        var document = HtmlEmail.Shell("Heading", markup);

        document.ShouldContain(markup);
        document.ShouldNotContain("&lt;strong&gt;");
    }

    [Fact]
    public void Shell_Should_Throw_When_ArgumentIsNull()
    {
        Should.Throw<ArgumentNullException>(() => HtmlEmail.Shell(null!, "<p>x</p>"));
        Should.Throw<ArgumentNullException>(() => HtmlEmail.Shell("Heading", null!));
    }

    [Fact]
    public void LinkAction_Should_RenderAnchor_When_Called()
    {
        var document = HtmlEmail.LinkAction(
            "Reset your password", "Use the link below.", "https://app.test/reset", "Reset password");

        document.ShouldContain("<a href=\"https://app.test/reset\"");
        document.ShouldContain(">Reset password</a>");
    }

    [Fact]
    public void LinkAction_Should_EncodeQuerySeparator_When_UrlHasMultipleParameters()
    {
        var document = HtmlEmail.LinkAction(
            "Confirm", "Intro", "https://app.test/c?token=a&email=b%2Bc", "Confirm");

        document.ShouldContain("token=a&amp;email=b%2Bc");
        document.ShouldNotContain("token=a&email=b%2Bc");
    }

    [Fact]
    public void LinkAction_Should_KeepUrlInsideAttribute_When_UrlContainsAQuote()
    {
        var document = HtmlEmail.LinkAction(
            "Heading", "Intro", "https://app.test/x?q=\"onmouseover=alert(1)", "Go");

        document.ShouldNotContain("q=\"onmouseover");
        document.ShouldContain("&quot;onmouseover=alert(1)");
    }

    [Fact]
    public void LinkAction_Should_EncodeIntroAndLabel_When_TheyContainMarkup()
    {
        var document = HtmlEmail.LinkAction(
            "Heading", "<i>intro</i>", "https://app.test/x", "<i>label</i>");

        document.ShouldNotContain("<i>intro</i>");
        document.ShouldNotContain("<i>label</i>");
        document.ShouldContain("&lt;i&gt;intro&lt;/i&gt;");
        document.ShouldContain("&lt;i&gt;label&lt;/i&gt;");
    }

    [Fact]
    public void Notice_Should_EncodeMessage_When_MessageContainsMarkup()
    {
        var document = HtmlEmail.Notice("Welcome!", "Hi <script>alert(1)</script>, thanks for registering.");

        document.ShouldStartWith("<!DOCTYPE html>");
        document.ShouldNotContain("<script>");
        document.ShouldContain("&lt;script&gt;alert(1)&lt;/script&gt;");
    }
}
