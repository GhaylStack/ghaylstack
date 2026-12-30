using System.Net;
using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SendGrid;
using SendGrid.Helpers.Mail;
using Shouldly;
using Xunit;

namespace Framework.Tests.Mailing;

public sealed class SendGridMailServiceTests
{
    [Fact]
    public async Task SendAsync_Should_MapTheBodies_ToTheirOwnMimeParts()
    {
        var client = ClientReturning(HttpStatusCode.Accepted);
        var request = new MailRequest(["dest@x.com"], "hi", "<p>rich</p>", textBody: "plain");

        await BuildService(client).SendAsync(request, CancellationToken.None);

        var sent = OnlyMessage(client);
        sent.Contents.Single(part => part.Type == "text/html").Value.ShouldBe("<p>rich</p>");
        sent.Contents.Single(part => part.Type == "text/plain").Value.ShouldBe("plain");
    }

    [Fact]
    public async Task SendAsync_Should_KeepAPlainTextPart_When_OnlyTheBodyIsSupplied()
    {
        var client = ClientReturning(HttpStatusCode.Accepted);
        var request = new MailRequest(["dest@x.com"], "hi", "just text");

        await BuildService(client).SendAsync(request, CancellationToken.None);

        var sent = OnlyMessage(client);
        sent.Contents.Single(part => part.Type == "text/plain").Value.ShouldBe("just text");
        sent.Contents.Single(part => part.Type == "text/html").Value.ShouldBe("just text");
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task SendAsync_When_TransientFailure_Should_Throw_ForRetry(HttpStatusCode status)
    {
        var service = BuildService(ClientReturning(status));
        var request = ValidRequest();

        Func<Task> send = () => service.SendAsync(request, CancellationToken.None);
        await send.ShouldThrowAsync<Exception>();
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task SendAsync_When_PermanentRejection_Should_NotThrow_ToAvoidRetryStorm(HttpStatusCode status)
    {
        var service = BuildService(ClientReturning(status));
        var request = ValidRequest();

        Func<Task> send = () => service.SendAsync(request, CancellationToken.None);
        await send.ShouldNotThrowAsync();
    }

    [Fact]
    public async Task SendAsync_When_SendGridReturnsAccepted_Should_Complete()
    {
        var service = BuildService(ClientReturning(HttpStatusCode.Accepted));
        var request = ValidRequest();

        Func<Task> send = () => service.SendAsync(request, CancellationToken.None);
        await send.ShouldNotThrowAsync();
    }

    private static SendGridMailService BuildService(ISendGridClient client)
    {
        const string sender = "noreply@x.com";
        var options = new MailOptions
        {
            UseSendGrid = true,
            From = sender,
            SendGrid = new SendGridOptions { ApiKey = "sg-key", From = sender }
        };
        return new SendGridMailService(Options.Create(options), client, NullLogger<SendGridMailService>.Instance);
    }

    private static ISendGridClient ClientReturning(HttpStatusCode status)
    {
        var client = Substitute.For<ISendGridClient>();
        var response = new Response(status, null, null);
        client.SendEmailAsync(Arg.Any<SendGridMessage>(), Arg.Any<CancellationToken>()).Returns(response);
        return client;
    }

    private static MailRequest ValidRequest() => new(["dest@x.com"], "hi", "body");

    private static SendGridMessage OnlyMessage(ISendGridClient client)
    {
        var call = client.ReceivedCalls().Single();
        return call.GetArguments()[0] as SendGridMessage
            ?? throw new InvalidOperationException("Expected a SendGridMessage as the first argument.");
    }
}
