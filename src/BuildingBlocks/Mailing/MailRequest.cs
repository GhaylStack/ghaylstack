using System.Collections.ObjectModel;

namespace GhaylStack.Framework.Mailing;

public class MailRequest(
    Collection<string> to,
    string subject,
    string? body = null,
    string? from = null,
    string? displayName = null,
    string? replyTo = null,
    string? replyToName = null,
    Collection<string>? bcc = null,
    Collection<string>? cc = null,
    IDictionary<string, byte[]>? attachmentData = null,
    IDictionary<string, string>? headers = null,
    string? textBody = null)
{
    public Collection<string> To { get; } = to ?? throw new ArgumentNullException(nameof(to));
    public Collection<string> Cc { get; } = cc ?? [];
    public Collection<string> Bcc { get; } = bcc ?? [];
    public string Subject { get; } = subject ?? throw new ArgumentNullException(nameof(subject));
    public string? Body { get; } = body;
    public string? TextBody { get; } = textBody;
    public string? From { get; } = from;
    public string? DisplayName { get; } = displayName;
    public string? ReplyTo { get; } = replyTo;
    public string? ReplyToName { get; } = replyToName;
    public IDictionary<string, byte[]> AttachmentData { get; } = attachmentData ?? new Dictionary<string, byte[]>();
    public IDictionary<string, string> Headers { get; } = headers ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}
