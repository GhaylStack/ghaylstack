using System.Collections.ObjectModel;
using GhaylStack.Framework.Mailing;
using Shouldly;
using Xunit;

namespace Framework.Tests.Mailing;

public sealed class MailRequestTests
{
    [Fact]
    public void Ctor_Should_AssignProvidedValues_When_FullArgsGiven()
    {
        Collection<string> recipients = ["a@x.com"];
        Collection<string> blindCopies = ["b@x.com"];
        Collection<string> copies = ["c@x.com"];
        var files = new Dictionary<string, byte[]> { ["file.txt"] = [1, 2] };
        var headers = new Dictionary<string, string> { ["X-Test"] = "1" };

        var request = new MailRequest(
            recipients, "subject", "body",
            from: "from@x.com", displayName: "Sender",
            replyTo: "reply@x.com", replyToName: "Reply",
            bcc: blindCopies, cc: copies,
            attachmentData: files, headers: headers, textBody: "plain body");

        request.To.ShouldBe(recipients);
        request.Subject.ShouldBe("subject");
        request.Body.ShouldBe("body");
        request.TextBody.ShouldBe("plain body");
        request.From.ShouldBe("from@x.com");
        request.DisplayName.ShouldBe("Sender");
        request.ReplyTo.ShouldBe("reply@x.com");
        request.ReplyToName.ShouldBe("Reply");
        request.Cc.ShouldBe(copies);
        request.Bcc.ShouldBe(blindCopies);
        request.AttachmentData.ShouldContainKey("file.txt");
        request.Headers["X-Test"].ShouldBe("1");
    }

    [Fact]
    public void Ctor_Should_DefaultCollections_When_OptionalArgsOmitted()
    {
        Collection<string> recipients = ["a@x.com"];
        var request = new MailRequest(recipients, "subject");

        request.Body.ShouldBeNull();
        request.TextBody.ShouldBeNull();
        request.From.ShouldBeNull();
        request.Cc.ShouldNotBeNull().ShouldBeEmpty();
        request.Bcc.ShouldNotBeNull().ShouldBeEmpty();
        request.AttachmentData.ShouldNotBeNull().ShouldBeEmpty();
        request.Headers.ShouldNotBeNull().ShouldBeEmpty();
    }
}
