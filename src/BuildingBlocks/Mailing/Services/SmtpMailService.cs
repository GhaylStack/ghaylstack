using System.Globalization;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace GhaylStack.Framework.Mailing.Services;

public class SmtpMailService(IOptions<MailOptions> settings, ILogger<SmtpMailService> logger) : IMailService
{
    private static readonly Action<ILogger, Exception?> CleanupWarning = LoggerMessage.Define(
        LogLevel.Warning, new EventId(1, "SmtpDisconnect"), "The SMTP session could not close cleanly.");

    private readonly MailOptions _options = settings?.Value ?? throw new ArgumentNullException(nameof(settings));
    private readonly ILogger<SmtpMailService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public async Task SendAsync(MailRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        using var client = new SmtpClient();
        await DeliverAsync(request, client, ct).ConfigureAwait(false);
    }

    private async Task DeliverAsync(MailRequest request, SmtpClient client, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var smtp = _options.Smtp;
        var sender = string.IsNullOrWhiteSpace(request.From) ? _options.From : request.From;
        if (smtp is null || string.IsNullOrWhiteSpace(smtp.Host) || string.IsNullOrWhiteSpace(sender))
        {
            throw ConfigurationError();
        }

        var authenticate = !string.IsNullOrWhiteSpace(smtp.UserName);
        var hasPassword = !string.IsNullOrWhiteSpace(smtp.Password);
        if (authenticate != hasPassword || (authenticate && smtp.Security == SecureSocketOptions.None))
        {
            throw ConfigurationError();
        }

        using var email = new MimeMessage();
        var envelope = PrepareEnvelope(email, request, sender);
        await AddAttachmentsAsync(email, request, ct).ConfigureAwait(false);

        try
        {
            await client.ConnectAsync(smtp.Host, smtp.Port, smtp.Security, ct).ConfigureAwait(false);
            if (authenticate)
            {
                if (!client.IsSecure)
                {
                    throw ConfigurationError();
                }

                await client.AuthenticateAsync(smtp.UserName!, smtp.Password!, ct).ConfigureAwait(false);
            }

            await client.SendAsync(envelope, ct).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            throw new InvalidOperationException(
                Arabic ? "تعذّر إرسال البريد الإلكتروني." : "Email delivery failed.", failure);
        }
        finally
        {
            await CloseAsync(client).ConfigureAwait(false);
        }
    }

    private async Task CloseAsync(SmtpClient client)
    {
        if (!client.IsConnected)
        {
            return;
        }

        try
        {
            // A canceled request must not interrupt cleanup or trigger a second delivery.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await client.DisconnectAsync(true, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            // Preserve both successful submissions and the original transport error.
            CleanupWarning(_logger, null);
        }
    }

    private SendRequest PrepareEnvelope(MimeMessage email, MailRequest request, string from)
    {
        var address = ParseAddress(from).Address;
        var sender = new MailboxAddress(CheckedText(request.DisplayName ?? _options.DisplayName), address);
        email.From.Add(new MailboxAddress(CheckedText(_options.DisplayName), address));
        email.Sender = sender;
        email.Subject = CheckedText(request.Subject) ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(request.ReplyTo))
        {
            var reply = ParseAddress(request.ReplyTo);
            email.ReplyTo.Add(new MailboxAddress(CheckedText(request.ReplyToName ?? reply.Name), reply.Address));
        }

        if (request.To.Count == 0)
        {
            throw InvalidMessage();
        }

        foreach (var recipient in request.To)
        {
            email.To.Add(ParseAddress(recipient));
        }

        email.Cc.AddRange(CopyAddresses(request.Cc));
        AddHeaders(email, request.Headers);

        // Bcc belongs to the SMTP envelope only. The MIME headers contain no blind recipients.
        var recipients = email.To.Mailboxes.Concat(email.Cc.Mailboxes).Concat(CopyAddresses(request.Bcc)).ToArray();
        return new SendRequest(email, sender, recipients);
    }

    private static IEnumerable<MailboxAddress> CopyAddresses(IEnumerable<string> addresses) =>
        addresses.Where(value => !string.IsNullOrWhiteSpace(value)).Select(ParseAddress);

    private static MailboxAddress ParseAddress(string value)
    {
        if (!MailboxAddress.TryParse(CheckedText(value)?.Trim(), out var mailbox) ||
            !mailbox.Address.Contains('@', StringComparison.Ordinal))
        {
            throw InvalidMessage();
        }

        return mailbox;
    }

    private static string? CheckedText(string? text) =>
        text?.Any(char.IsControl) == true ? throw InvalidMessage() : text;

    private static void AddHeaders(MimeMessage message, IDictionary<string, string> headers)
    {
        foreach (var (name, value) in headers)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(CheckedText(value)) ||
                !AllowedHeader(name, value) || message.Headers.Contains(name))
            {
                throw InvalidMessage();
            }

            message.Headers.Add(name, value);
        }

        if (message.Headers.Contains("List-Unsubscribe-Post") &&
            message.Headers["List-Unsubscribe"]?.Contains("<https://", StringComparison.OrdinalIgnoreCase) != true)
        {
            throw InvalidMessage();
        }
    }

    private static bool AllowedHeader(string name, string value) =>
        name.ToUpperInvariant() switch
        {
            "LIST-UNSUBSCRIBE" => value.Split(',', StringSplitOptions.TrimEntries).All(IsRemovalAddress),
            "LIST-UNSUBSCRIBE-POST" => value.Equals("List-Unsubscribe=One-Click", StringComparison.Ordinal),
            "IN-REPLY-TO" or "REFERENCES" => value.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(IsMessageId),
            _ => IsExtension(name)
        };

    private static bool IsExtension(string name)
    {
        if (!name.StartsWith("X-", StringComparison.OrdinalIgnoreCase) || name.Length < 3 ||
            name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
        {
            return false;
        }

        // Keep provider commands and envelope, routing and signing overrides out of MIME.
        return name.Split('-').Skip(1).All(part => part.ToUpperInvariant() is not
            ("TO" or "CC" or "BCC" or "FROM" or "SENDER" or "ORIGINAL" or "ENVELOPE" or "RESENT" or
             "AUTHENTICATION" or "ROUTE" or "FORWARDED" or "RETURN" or "DKIM" or "SIGNATURE" or
             "SMTPAPI" or "MAILGUN" or "SES" or "SENDGRID" or "RECIPIENT" or "RECIPIENTS"));
    }

    private static bool IsMessageId(string value) =>
        value is ['<', .., '>'] && MailboxAddress.TryParse(value[1..^1], out var id) &&
        id.Address.Contains('@', StringComparison.Ordinal) && id.Address.Equals(value[1..^1], StringComparison.Ordinal);

    private static bool IsRemovalAddress(string value)
    {
        if (value is not ['<', .., '>'] || !Uri.TryCreate(value[1..^1], UriKind.Absolute, out var uri) ||
            Uri.UnescapeDataString(value).Any(char.IsControl))
        {
            return false;
        }

        return uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && uri.Host.Length != 0 ||
            uri.Scheme == Uri.UriSchemeMailto && uri.Query.Length == 0 && uri.UserInfo.Length != 0 && uri.Host.Length != 0;
    }

    internal static Task AddAttachmentsAsync(MimeMessage email, MailRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        email.Body = BuildBody(request, ct);
        return Task.CompletedTask;
    }

    private static MimeEntity BuildBody(MailRequest request, CancellationToken ct)
    {
        // Everything is already in memory. Copy the bytes before the first transport await.
        var body = new BodyBuilder { HtmlBody = request.Body, TextBody = request.TextBody };
        foreach (var (name, bytes) in request.AttachmentData)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.Any(char.IsControl) ||
                name.AsSpan().ContainsAny('/', '\\', ':') || bytes is null)
            {
                throw InvalidMessage();
            }

            body.Attachments.Add(name, bytes.AsSpan().ToArray());
        }

        return body.ToMessageBody();
    }

    private static bool Arabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    private static InvalidOperationException ConfigurationError() =>
        new(Arabic ? "إعدادات البريد الإلكتروني غير مكتملة أو غير آمنة." : "The mail configuration is incomplete or insecure.");

    private static ArgumentException InvalidMessage() =>
        new(Arabic ? "بيانات رسالة البريد الإلكتروني غير صالحة." : "The email message is invalid.");
}
