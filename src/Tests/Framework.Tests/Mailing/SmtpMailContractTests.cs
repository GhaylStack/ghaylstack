using System.Globalization;
using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Framework.Tests.Mailing;

public sealed class SmtpMailContractTests
{
    [Fact]
    public void Constructor_requires_settings_and_their_value_before_the_logger()
    {
        var empty = Substitute.For<IOptions<MailOptions>>();
        empty.Value.Returns((MailOptions)null!);

        Assert.Throws<ArgumentNullException>("settings", () => new SmtpMailService(null!, null!));
        Assert.Throws<ArgumentNullException>("settings", () => new SmtpMailService(empty, null!));
        Assert.Throws<ArgumentNullException>("logger", () => new SmtpMailService(Options.Create(new MailOptions()), null!));
    }

    [Fact]
    public async Task Send_checks_request_then_cancellation_before_reading_incomplete_configuration()
    {
        var settings = Substitute.For<IOptions<MailOptions>>();
        settings.Value.Returns(new MailOptions());
        var mail = new SmtpMailService(settings, NullLogger<SmtpMailService>.Instance);
        var cancelled = new CancellationToken(canceled: true);

        Task missing = mail.SendAsync(null!, cancelled);
        await Assert.ThrowsAsync<ArgumentNullException>("request", () => missing);
        var failure = await Assert.ThrowsAsync<OperationCanceledException>(
            () => mail.SendAsync(new MailRequest([], "Subject"), cancelled));
        Assert.Equal(cancelled, failure.CancellationToken);
        _ = settings.Received(1).Value;
    }

    [Theory]
    [InlineData("ar-OM", "إعدادات البريد الإلكتروني غير مكتملة أو غير آمنة.")]
    [InlineData("en-US", "The mail configuration is incomplete or insecure.")]
    public async Task Configuration_errors_precede_recipient_validation_and_follow_the_current_ui_culture(
        string culture, string expected)
    {
        // No transport is configured. Keep both an empty recipient list and an invalid port as backstops.
        var options = new MailOptions { From = "sender@example.invalid" };
        var mail = new SmtpMailService(Options.Create(options), NullLogger<SmtpMailService>.Instance);
        var request = new MailRequest([], "Subject", from: " ");
        var saved = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            await CheckAsync();
            options.Smtp = new SmtpOptions { Host = "  ", Port = -1 };
            await CheckAsync();
            options.Smtp.Host = "offline.invalid";
            options.From = null;
            await CheckAsync();
        }
        finally
        {
            CultureInfo.CurrentUICulture = saved;
        }

        async Task CheckAsync()
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => mail.SendAsync(request, CancellationToken.None));
            Assert.Equal(expected, error.Message);
            Assert.Null(error.InnerException);
        }
    }

    [Fact]
    public void Preparation_rejects_null_arguments_synchronously_before_cancellation()
    {
        using var email = new MimeMessage();
        var cancelled = new CancellationToken(canceled: true);
        Assert.Throws<ArgumentNullException>("email", () => Prepare(null!, null!, cancelled));
        Assert.Throws<ArgumentNullException>("request", () => Prepare(email, null!, cancelled));
        var error = Assert.Throws<OperationCanceledException>(
            () => Prepare(email, new MailRequest([], "Subject"), cancelled));
        Assert.Equal(cancelled, error.CancellationToken);
        Assert.Null(email.Body);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("nested/name.pdf")]
    [InlineData("nested\\name.pdf")]
    [InlineData("a:b")]
    [InlineData("bill\u0085.pdf")]
    [InlineData("bill\0.pdf")]
    [InlineData(null)]
    public void Invalid_attachment_keeps_the_existing_body_even_after_a_valid_entry(string? name)
    {
        using var email = new MimeMessage { Body = new TextPart("plain") { Text = "Previous" } };
        var previous = email.Body;
        var request = new MailRequest([], "Subject", "<p>Replacement</p>");
        request.AttachmentData.Add("first.bin", [1]);
        request.AttachmentData.Add(name ?? "missing.bin", name is null ? null! : [2]);

        var error = Assert.Throws<ArgumentException>(() => Prepare(email, request, CancellationToken.None));

        Assert.Null(error.ParamName);
        Assert.Same(previous, email.Body);
        Assert.Equal("Previous", email.TextBody);
    }

    [Fact]
    public void Cancellation_between_entries_wins_over_an_invalid_filename_and_prevents_partial_replacement()
    {
        using var stop = new CancellationTokenSource();
        using var email = new MimeMessage { Body = new TextPart("plain") { Text = "Previous" } };
        var items = Substitute.For<IDictionary<string, byte[]>>();
        items.GetEnumerator().Returns(_ => Data().GetEnumerator());
        var request = new MailRequest([], "Subject", attachmentData: items);

        var error = Assert.Throws<OperationCanceledException>(() => Prepare(email, request, stop.Token));

        Assert.Equal(stop.Token, error.CancellationToken);
        Assert.Equal("Previous", email.TextBody);

        IEnumerable<KeyValuePair<string, byte[]>> Data()
        {
            yield return new("valid.bin", [1]);
            stop.Cancel();
            yield return new("..", [2]);
        }
    }

    [Fact]
    public async Task Preparation_snapshots_binary_data_in_order_and_keeps_an_empty_file()
    {
        using var email = new MimeMessage { Subject = "Existing subject" };
        var request = new MailRequest([], "Subject", textBody: "Plain only");
        byte[] bytes = [255, 0, 1];
        request.AttachmentData.Add("z.bin", bytes);
        request.AttachmentData.Add("a.bin", []);

        await PrepareAndCheckCompletionAsync(email, request);
        bytes[0] = 0;

        Assert.Equal("Existing subject", email.Subject);
        Assert.Equal("Plain only", email.TextBody);
        Assert.Null(email.HtmlBody);
        Assert.Collection(email.Attachments,
            part => CheckPart(part, "z.bin", [255, 0, 1]),
            part => CheckPart(part, "a.bin", []));

        static async Task PrepareAndCheckCompletionAsync(MimeMessage message, MailRequest input)
        {
            var prepared = SmtpMailService.AddAttachmentsAsync(message, input, CancellationToken.None);
            var completedImmediately = prepared.IsCompletedSuccessfully;
            await prepared;
            Assert.True(completedImmediately);
        }

        static void CheckPart(MimeEntity entity, string filename, byte[] expected)
        {
            var part = Assert.IsAssignableFrom<MimePart>(entity);
            Assert.Equal(filename, part.FileName);
            using var decoded = new MemoryStream();
            part.Content.ShouldNotBeNull().DecodeTo(decoded);
            Assert.Equal(expected, decoded.ToArray());
        }
    }

    // Only exceptions thrown before the method returns its Task satisfy the synchronous failure contract.
    private static void Prepare(MimeMessage email, MailRequest request, CancellationToken ct) =>
        _ = SmtpMailService.AddAttachmentsAsync(email, request, ct);
}
