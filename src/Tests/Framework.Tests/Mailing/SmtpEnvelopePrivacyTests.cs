using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
using MailKit.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit;

namespace Framework.Tests.Mailing;

public sealed class SmtpEnvelopePrivacyTests
{
    private const string FirstAddress = "archive@private.invalid";
    private const string SecondAddress = "review@private.invalid";
    private const string FirstName = "SilentArchivist";
    private const string SecondName = "SilentReviewer";

    [Fact]
    public async Task SendAsync_DeliversBlindCopiesInTheEnvelopeOnly()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start(1);
        MailOptions settings = new()
        {
            From = "default@example.invalid",
            DisplayName = "Public Office",
            Smtp = new SmtpOptions
            {
                Host = IPAddress.Loopback.ToString(),
                Port = ((IPEndPoint)listener.LocalEndpoint).Port,
                Security = SecureSocketOptions.None
            }
        };
        SmtpMailService service = new(Options.Create(settings), NullLogger<SmtpMailService>.Instance);
        MailRequest request = new(
            to: ["Primary Reader <reader@example.invalid>"],
            subject: "Office notice",
            body: "<p>Meeting confirmed.</p>",
            from: "Embedded Name <dispatch@example.invalid>",
            displayName: "Delivery Desk",
            replyTo: "Embedded Reply <reply@example.invalid>",
            replyToName: "Response Desk",
            bcc: [$"{FirstName} <{FirstAddress}>", " ", $"{SecondName} <{SecondAddress}>"],
            cc: [" ", "Visible Editor <editor@example.invalid>"],
            textBody: "Meeting confirmed.");

        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        List<string> envelope = [];
        string data = await SendAndCaptureAsync(service, request, listener, envelope, deadline.Token);

        string[] expected =
        [
            "MAIL FROM:<dispatch@example.invalid>",
            "RCPT TO:<reader@example.invalid>",
            "RCPT TO:<editor@example.invalid>",
            $"RCPT TO:<{FirstAddress}>",
            $"RCPT TO:<{SecondAddress}>"
        ];
        Assert.True(expected.SequenceEqual(envelope, StringComparer.OrdinalIgnoreCase), "Unexpected SMTP envelope or recipient order.");
        Assert.False(DisclosesIdentity(data), "A blind recipient appeared in SMTP DATA.");

        using MemoryStream content = new(Encoding.ASCII.GetBytes(data));
        using MimeMessage message = await MimeMessage.LoadAsync(content, deadline.Token);
        Assert.False(DisclosesIdentity(message.Headers), "A message header disclosed blind-copy information.");
        Assert.NotNull(message.Body);
        Assert.False(DisclosesIdentity(message.Body.Headers), "A MIME header disclosed blind-copy information.");
        foreach (MimeEntity part in message.BodyParts)
        {
            Assert.False(DisclosesIdentity(part.Headers), "A part header disclosed blind-copy information.");
            if (part is TextPart text)
            {
                Assert.False(DisclosesIdentity(text.Text), "A decoded body disclosed a blind recipient.");
            }
        }

        Assert.NotNull(message.TextBody);
        Assert.NotNull(message.HtmlBody);
        AssertMailbox(Assert.Single(message.From), "dispatch@example.invalid", "Public Office");
        Assert.NotNull(message.Sender);
        AssertMailbox(message.Sender, "dispatch@example.invalid", "Delivery Desk");
        AssertMailbox(Assert.Single(message.ReplyTo), "reply@example.invalid", "Response Desk");
        AssertMailbox(Assert.Single(message.To), "reader@example.invalid", "Primary Reader");
        AssertMailbox(Assert.Single(message.Cc), "editor@example.invalid", "Visible Editor");
    }

    private static async Task<string> SendAndCaptureAsync(
        SmtpMailService service, MailRequest request, TcpListener listener, List<string> envelope, CancellationToken ct)
    {
        Task send = service.SendAsync(request, ct);
        Task<string> capture = CaptureAsync(listener, envelope, ct);
        await Task.WhenAll(send, capture);
        return await capture;
    }

    private static void AssertMailbox(InternetAddress address, string expectedAddress, string expectedName)
    {
        MailboxAddress mailbox = Assert.IsType<MailboxAddress>(address);
        Assert.Equal(expectedAddress, mailbox.Address);
        Assert.Equal(expectedName, mailbox.Name);
    }

    private static bool DisclosesIdentity(HeaderList headers)
    {
        return headers.Any(static header => header.Id is HeaderId.Bcc or HeaderId.ResentBcc
            || DisclosesIdentity(header.Field) || DisclosesIdentity(header.Value));
    }

    private static bool DisclosesIdentity(string value)
    {
        return value.Contains(FirstAddress, StringComparison.OrdinalIgnoreCase)
            || value.Contains(SecondAddress, StringComparison.OrdinalIgnoreCase)
            || value.Contains(FirstName, StringComparison.OrdinalIgnoreCase)
            || value.Contains(SecondName, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string> CaptureAsync(TcpListener listener, List<string> envelope, CancellationToken ct)
    {
        using TcpClient client = await listener.AcceptTcpClientAsync(ct);
        await using NetworkStream stream = client.GetStream();
        using StreamReader reader = new(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        int lines = 0;

        async ValueTask<string> ReadAsync()
        {
            lines++;
            string? line = await reader.ReadLineAsync(ct);
            return lines <= 128 && line is { Length: <= 1024 }
                ? line
                : throw new InvalidDataException("Incomplete or oversized SMTP exchange.");
        }

        ValueTask ReplyAsync(string reply)
        {
            return stream.WriteAsync(Encoding.ASCII.GetBytes(reply + "\r\n"), ct);
        }

        await ReplyAsync("220 capture.invalid ready");
        string greeting = await ReadAsync();
        if (!greeting.StartsWith("EHLO ", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Expected an SMTP greeting.");
        }

        await ReplyAsync("250 capture.invalid");
        string command = await ReadAsync();
        while (command.StartsWith("MAIL FROM:", StringComparison.OrdinalIgnoreCase)
            || command.StartsWith("RCPT TO:", StringComparison.OrdinalIgnoreCase))
        {
            envelope.Add(command);
            await ReplyAsync("250 OK");
            command = await ReadAsync();
        }

        if (command != "DATA")
        {
            throw new InvalidDataException("Expected SMTP DATA.");
        }

        await ReplyAsync("354 Send message");
        StringBuilder data = new();
        string line = await ReadAsync();
        while (line != ".")
        {
            data.Append(line.StartsWith("..", StringComparison.Ordinal) ? line[1..] : line).Append("\r\n");
            line = await ReadAsync();
        }

        await ReplyAsync("250 Accepted");
        if (await ReadAsync() != "QUIT")
        {
            throw new InvalidDataException("Expected SMTP QUIT.");
        }

        await ReplyAsync("221 Closing");
        return data.ToString();
    }
}