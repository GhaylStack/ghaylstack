using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
using MimeKit;
using Shouldly;
using Xunit;

namespace Framework.Tests.Mailing;

public sealed class SmtpMailServiceTests
{
    [Fact]
    public async Task Body_Should_CarryBothParts_When_TheCallerSuppliesText()
    {
        var request = new MailRequest(["dest@x.com"], "hi", "<p>rich</p>", textBody: "plain");
        using var message = await BuildAsync(request);

        message.HtmlBody.ShouldBe("<p>rich</p>");
        message.TextBody.ShouldBe("plain");
        message.Body.ShouldNotBeNull().ContentType.MimeType.ShouldBe("multipart/alternative");
    }

    [Fact]
    public async Task Body_Should_BeHtmlOnly_When_TheCallerSuppliesNoText()
    {
        var request = new MailRequest(["dest@x.com"], "hi", "<p>rich</p>");
        using var message = await BuildAsync(request);

        message.HtmlBody.ShouldBe("<p>rich</p>");
        message.TextBody.ShouldBeNull();
        message.Body.ShouldNotBeNull().ContentType.MimeType.ShouldBe("text/html");
    }

    [Fact]
    public async Task Body_Should_KeepBothParts_When_AnAttachmentIsPresent()
    {
        var invoice = new Dictionary<string, byte[]> { ["invoice.pdf"] = [1, 2, 3] };
        var request = new MailRequest(
            ["dest@x.com"], "hi", "<p>rich</p>", attachmentData: invoice, textBody: "plain");
        using var message = await BuildAsync(request);

        message.Body.ShouldNotBeNull().ContentType.MimeType.ShouldBe("multipart/mixed");
        message.HtmlBody.ShouldBe("<p>rich</p>");
        message.TextBody.ShouldBe("plain");
        var attachment = message.Attachments.Single();
        attachment.ContentDisposition.ShouldNotBeNull().FileName.ShouldBe("invoice.pdf");
    }

    private static async Task<MimeMessage> BuildAsync(MailRequest request)
    {
        var message = new MimeMessage();
        try
        {
            await SmtpMailService.AddAttachmentsAsync(message, request, CancellationToken.None);
            return message;
        }
        catch
        {
            message.Dispose();
            throw;
        }
    }
}
